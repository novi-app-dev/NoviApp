using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Ride create / edit rules shared by the call center (RidesController) and the partner portal (PartnerController):
/// company defaults, geocoding, zone / stand, stops, route, price estimate, special requests.
/// Errors are returned as the ProblemDetails title of a 400 answer (English; translated by Messages).
/// </summary>
public class RideEditor(TaxiDbContext db, NominatimClient nominatim, OsrmClient osrm, PhoneNormalizer phones, MapAreas areas)
{
    /// <summary>The active, unblocked app user of the ride's phone: by its phone_numbers row, else by the passenger phone.</summary>
    private async Task<int?> AppUserForPhoneAsync(Ride r)
    {
        if (r.PhoneNumberId is null && r.PassengerPhone is null) return null;
        var users = db.MobileUsers.Where(m => m.Active && !m.Blocked);
        int? id = null;
        if (r.PhoneNumberId is { } numberId)
            id = await users.Where(m => m.PhoneNumberId == numberId).Select(m => (int?)m.Id).FirstOrDefaultAsync();
        if (id is null && r.PassengerPhone is { } phone)
            id = await users.Where(m => m.Phone == phone).Select(m => (int?)m.Id).FirstOrDefaultAsync();
        return id;
    }

    /// <summary>Copies the request onto the ride: people, defaults, geocoding, route, estimate, special requests.</summary>
    public async Task<string?> ApplyAsync(Ride r, RideRequest req, bool isNew, int userId)
    {
        // passenger and who orders
        // new ride: request values override what the call filled in; update: full replace
        var previousCompanyId = r.CompanyId;
        if (!isNew || req.ClientId is not null) r.ClientId = req.ClientId;
        if (!isNew || req.CompanyId is not null) r.CompanyId = req.CompanyId;
        if (r.ClientId is not null && r.CompanyId is null)
            r.CompanyId = await db.Clients.Where(c => c.Id == r.ClientId).Select(c => c.CompanyId).FirstOrDefaultAsync();
        var companyChanged = isNew || r.CompanyId != previousCompanyId;

        var previousPhone = r.PassengerPhone;
        if (!string.IsNullOrWhiteSpace(req.PassengerPhone))
        {
            r.PassengerPhone = phones.Normalize(req.PassengerPhone);
            if (r.PassengerPhone is null) return "Passenger phone is not a valid number";
        }

        // app customer (ride-end email): the id sent (the app), else the active app user with the ride's phone
        // (new ride, or the phone changed; an edit without a new phone keeps it)
        if (req.MobileUserId is { } mobileUserId)
        {
            if (!await db.MobileUsers.AnyAsync(m => m.Id == mobileUserId && m.Active && !m.Blocked)) return "App user not found";
            r.MobileUserId = mobileUserId;
        }
        else if (isNew || r.PassengerPhone != previousPhone)
            r.MobileUserId = await AppUserForPhoneAsync(r);
        r.PassengerName = req.PassengerName;
        r.Passengers = req.Passengers ?? 1;
        r.Source = req.Source;
        r.PickupAt = req.PickupAt?.ToUniversalTime();
        // only a pre-booking has a "send ahead" time; left out on an edit = unchanged
        if (r.PickupAt is null) r.PrebookAlertMinutes = null;
        else if (req.PrebookAlertMinutes is { } alert) r.PrebookAlertMinutes = alert;
        else r.PrebookAlertMinutes ??= await SettingsController.PrebookDefaultAsync(db);
        r.Note = req.Note;
        r.MailLanguage = req.MailLanguage;

        // tariff, payment type, discount, signature: from the request, else the company, else the default tariff
        var company = r.CompanyId is null ? null : await db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == r.CompanyId);
        if (r.CompanyId is not null && company is null) return "Company not found";
        if (companyChanged)
        {
            r.DiscountPercent = company?.DiscountPercent;
            r.SignatureRequired = company?.SignatureRequired ?? false;
        }
        var tariff = await TariffAsync(req.TariffId, companyChanged ? company?.DefaultTariffId : r.TariffId);
        if (tariff is null) return "No tariff: send tariffId or set a default tariff";
        r.TariffId = tariff.Id;

        r.PaymentTypeId = req.PaymentTypeId ?? (companyChanged ? company?.DefaultPaymentTypeId : r.PaymentTypeId);
        if (r.PaymentTypeId is not null)
        {
            var pt = await db.PaymentTypes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.PaymentTypeId);
            if (pt is null) return "Payment type not found";
            if (r.Source == RideSource.Phone && !pt.CallCenter)
                return $"Payment type {pt.Code} can't be used by the call center";
        }

        // addresses → coordinates
        var pickupChanged = isNew || req.PickupAddress != r.PickupAddress || req.PickupLat is not null;
        var destinationChanged = isNew || req.DestinationAddress != r.DestinationAddress || req.DestinationLat is not null;
        r.PickupAddress = req.PickupAddress.Trim();
        r.DestinationAddress = string.IsNullOrWhiteSpace(req.DestinationAddress) ? null : req.DestinationAddress.Trim();
        if (pickupChanged)
        {
            var p = await LocateAsync(r.PickupAddress, req.PickupLat, req.PickupLng);
            if (p.Error is not null) return $"Pickup address not found: {r.PickupAddress}";
            (r.PickupLat, r.PickupLng) = (p.Lat, p.Lng);
            var (zone, stand) = r is { PickupLat: { } zlat, PickupLng: { } zlng }
                ? await areas.LocateAsync((double)zlat, (double)zlng)
                : (null, null);
            // no choice sent: zone and stand follow the pickup
            if (req.ZoneId is null) r.ZoneId = zone?.Id;
            if (req.StandId is null) r.StandId = stand?.Id;
        }
        // zone chosen in the order form: 0 = no zone, otherwise that zone (whatever the polygons say)
        if (req.ZoneId is { } chosenZone)
        {
            if (chosenZone != 0 && !await db.Zones.AnyAsync(x => x.Id == chosenZone)) return "Zone not found";
            r.ZoneId = chosenZone == 0 ? null : chosenZone;
        }
        // stand chosen in the order form: 0 = no stand, otherwise that stand (whatever the polygons say)
        if (req.StandId is { } chosen)
        {
            if (chosen != 0 && !await db.Stands.AnyAsync(x => x.Id == chosen)) return "Stand not found";
            r.StandId = chosen == 0 ? null : chosen;
        }
        if (destinationChanged)
        {
            if (r.DestinationAddress is null) (r.DestinationLat, r.DestinationLng) = (null, null);
            else
            {
                var d = await LocateAsync(r.DestinationAddress, req.DestinationLat, req.DestinationLng);
                if (d.Error is not null) return $"Destination address not found: {r.DestinationAddress}";
                (r.DestinationLat, r.DestinationLng) = (d.Lat, d.Lng);
            }
        }

        // extra stops: the list sent replaces the ride's (null on an edit = unchanged); unchanged stops keep their spot
        var stopsChanged = false;
        if (req.Stops is not null)
        {
            // rows are updated in place per position (no delete + insert of the same key)
            for (var i = 0; i < req.Stops.Count; i++)
            {
                var s = req.Stops[i];
                var address = s.Address.Trim();
                var position = (short)(i + 1);
                var row = r.Stops.FirstOrDefault(x => x.Position == position);
                if (row is not null && row.Address == address && s.Lat is null) continue; // same address, already located
                if (row is not null && row.Address == address && row.Lat == s.Lat && row.Lng == s.Lng) continue;
                var p = await LocateAsync(address, s.Lat, s.Lng);
                if (p.Error is not null) return $"Stop address not found: {address}";
                if (row is null) r.Stops.Add(new RideStop { Position = position, Address = address, Lat = p.Lat, Lng = p.Lng });
                else (row.Address, row.Lat, row.Lng) = (address, p.Lat, p.Lng);
                stopsChanged = true;
            }
            stopsChanged |= r.Stops.RemoveAll(x => x.Position > req.Stops.Count) > 0;
        }
        if (r.Stops.Count > 0 && r.DestinationAddress is null)
            return "Enter the destination after the stops";

        // route + estimate (empty when maps are off or there is no destination); through the stops in order
        if (pickupChanged || destinationChanged || stopsChanged)
        {
            r.RouteDistanceKm = null;
            r.RouteDurationMin = null;
            if (RoutePoints(r) is { } points && await osrm.RouteAsync(points) is { } route)
            {
                r.RouteDistanceKm = route.DistanceKm;
                r.RouteDurationMin = route.DurationMin;
            }
        }
        if (r.RouteDistanceKm is { } km)
        {
            var estimate = PriceCalculator.Estimate(tariff, km, r.DiscountPercent);
            (r.EstimatedPriceMin, r.EstimatedPriceMax) = (estimate.Min, estimate.Max);
        }
        else (r.EstimatedPriceMin, r.EstimatedPriceMax) = (null, null);

        // special requests: from the request, else (new ride / other company) from the company
        var categoryIds = req.CategoryIds
            ?? (companyChanged && company is not null
                ? await db.CompanyCategories.Where(cc => cc.CompanyId == company.Id).Select(cc => cc.CategoryId).ToListAsync()
                : null);
        if (categoryIds is not null && await SetCategoriesAsync(r, categoryIds, userId) is { } error) return error;
        return null;
    }

    /// <summary>
    /// Route and price estimate before the ride is saved. Tariff and discount are chosen the same way as when the ride
    /// is created: tariffId, else the company's default tariff, else the default tariff.
    /// </summary>
    public async Task<(EstimateResult? Result, string? Error)> EstimateAsync(EstimateRequest req, CancellationToken ct)
    {
        var companyId = req.CompanyId ?? (req.ClientId is null ? null
            : await db.Clients.Where(c => c.Id == req.ClientId).Select(c => c.CompanyId).FirstOrDefaultAsync(ct));
        var company = companyId is null ? null : await db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);
        if (companyId is not null && company is null) return (null, "Company not found");
        var tariff = await TariffAsync(req.TariffId, company?.DefaultTariffId);
        if (tariff is null) return (null, "No tariff: send tariffId or set a default tariff");

        if (req.Stops is { Count: > RideStop.Max }) return (null, "At most 3 stops");
        var points = new List<GeoPoint> { new((double)req.PickupLat!.Value, (double)req.PickupLng!.Value) };
        points.AddRange((req.Stops ?? []).Select(s => new GeoPoint((double)s.Lat, (double)s.Lng)));
        points.Add(new((double)req.DestinationLat!.Value, (double)req.DestinationLng!.Value));
        var route = await osrm.RouteAsync(points, shape: true, ct);
        var price = route is null ? null : PriceCalculator.Estimate(tariff, route.DistanceKm, company?.DiscountPercent);
        return (new EstimateResult(tariff.Id, tariff.Name, company?.DiscountPercent,
            route?.DistanceKm, route?.DurationMin, price?.Min, price?.Max, route?.Shape), null);
    }

    /// <summary>Replaces the ride's special requests.</summary>
    public async Task<string?> SetCategoriesAsync(Ride r, List<int> categoryIds, int userId)
    {
        var wanted = categoryIds.Distinct().ToHashSet();
        if (await db.Categories.CountAsync(c => wanted.Contains(c.Id)) != wanted.Count)
            return "Unknown category id";
        r.Categories.RemoveAll(rc => !wanted.Contains(rc.CategoryId));
        foreach (var cid in wanted.Where(cid => r.Categories.All(rc => rc.CategoryId != cid)))
            r.Categories.Add(new RideCategory { CategoryId = cid, CreatedById = userId, CreatedAt = DateTime.UtcNow });
        return null;
    }

    /// <summary>Pickup, stops in order, destination; null when any of them has no coordinates.</summary>
    private static List<GeoPoint>? RoutePoints(Ride r)
    {
        var all = new List<(decimal? Lat, decimal? Lng)> { (r.PickupLat, r.PickupLng) };
        all.AddRange(r.Stops.OrderBy(s => s.Position).Select(s => (s.Lat, s.Lng)));
        all.Add((r.DestinationLat, r.DestinationLng));
        return all.All(p => p.Lat is not null && p.Lng is not null)
            ? all.Select(p => new GeoPoint((double)p.Lat!.Value, (double)p.Lng!.Value)).ToList()
            : null;
    }

    /// <summary>Uses the given coordinates, else the first Nominatim hit. Error only when geocoding is on and finds nothing.</summary>
    private async Task<(decimal? Lat, decimal? Lng, string? Error)> LocateAsync(string address, decimal? lat, decimal? lng)
    {
        if (lat is not null && lng is not null) return (lat, lng, null);
        if (!nominatim.Enabled) return (null, null, null);
        var hit = (await nominatim.SearchAsync(address, 1)).FirstOrDefault();
        return hit is null ? (null, null, "not found") : (Math.Round((decimal)hit.Lat, 6), Math.Round((decimal)hit.Lng, 6), null);
    }

    /// <summary>The requested tariff, else the fallback (company default / ride's current), else the default tariff.</summary>
    private async Task<Tariff?> TariffAsync(int? requested, int? fallback)
    {
        var id = requested ?? fallback
            ?? await db.Tariffs.Where(t => t.IsDefault).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        return id is null ? null : await db.Tariffs.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
    }
}
