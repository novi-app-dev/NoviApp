using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Geo;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Taxi orders. Flow: POST (ordered) → assign → pickup → complete; cancel / no-show end a ride early.
/// Addresses are geocoded with Nominatim, the route and price estimate come from OSRM + the tariff.
/// Rides are never deleted; finished ones move to the history database after RideArchive:AfterDays.
/// </summary>
public class RidesController(TaxiDbContext db, NominatimClient nominatim, OsrmClient osrm, PhoneNormalizer phones,
    NearestUnitFinder nearest, UnitTracker tracker, DispatchNotifier notify, DocumentExpiry documents, MapAreas areas,
    CarSuggester suggester)
    : ApiControllerBase(db)
{
    /// <param name="phone">A caller's rides, any format: rides from that number's calls or with it as passenger phone.</param>
    /// <param name="search">Text in the pickup / destination address, passenger, client, company or note; "#123" or "123" = ride id.</param>
    /// <param name="byPickup">from / to (and the order) by pickup time (order time for as-soon-as-possible rides) instead of order time.</param>
    [HttpGet]
    public async Task<PagedResult<RideDto>> GetAll(RideStatus? status, DateTime? from, DateTime? to, int? driverId,
        int? companyId, int? clientId, int? phoneNumberId, string? phone, int? paymentTypeId, string? search,
        bool byPickup = false, int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Db.Rides.AsQueryable();
        if (status is not null) q = q.Where(r => r.Status == status);
        if (byPickup)
        {
            if (from is not null) q = q.Where(r => (r.PickupAt ?? r.CreatedAt) >= from.Value.ToUniversalTime());
            if (to is not null) q = q.Where(r => (r.PickupAt ?? r.CreatedAt) < to.Value.ToUniversalTime());
        }
        else
        {
            if (from is not null) q = q.Where(r => r.CreatedAt >= from.Value.ToUniversalTime());
            if (to is not null) q = q.Where(r => r.CreatedAt < to.Value.ToUniversalTime());
        }
        if (driverId is not null) q = q.Where(r => r.DriverId == driverId);
        if (companyId is not null) q = q.Where(r => r.CompanyId == companyId);
        if (clientId is not null) q = q.Where(r => r.ClientId == clientId);
        if (phoneNumberId is not null) q = q.Where(r => r.PhoneNumberId == phoneNumberId);
        if (paymentTypeId is not null) q = q.Where(r => r.PaymentTypeId == paymentTypeId);
        // a caller's rides: ordered from their number (call) or with it as passenger phone (typed in)
        if (!string.IsNullOrWhiteSpace(phone))
        {
            var p = phones.Normalize(phone);
            q = p is null ? q.Where(_ => false) : q.Where(r => r.PassengerPhone == p || r.PhoneNumber!.Phone == p);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            if (long.TryParse(s.TrimStart('#'), out var rideId)) q = q.Where(r => r.Id == rideId);
            else
            {
                var like = SearchText.Like(s);
                q = q.Where(r => EF.Functions.ILike(r.PickupAddress, like, "\\")
                    || EF.Functions.ILike(r.DestinationAddress ?? "", like, "\\")
                    || r.Stops.Any(st => EF.Functions.ILike(st.Address, like, "\\"))
                    || EF.Functions.ILike(r.PassengerName ?? "", like, "\\")
                    || EF.Functions.ILike(r.Note ?? "", like, "\\")
                    || (r.Client != null && EF.Functions.ILike(r.Client.Name, like, "\\"))
                    || (r.Company != null && EF.Functions.ILike(r.Company.Name, like, "\\")));
            }
        }
        var total = await q.CountAsync();
        var ordered = byPickup ? q.OrderByDescending(r => r.PickupAt ?? r.CreatedAt) : q.OrderByDescending(r => r.CreatedAt);
        var items = await ordered.ThenByDescending(r => r.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(RideDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    /// <summary>Dispatcher board: ordered, assigned and picked-up rides, by pickup time (as-soon-as-possible rides by order time).</summary>
    [HttpGet("open")]
    public async Task<List<RideDto>> GetOpen() =>
        await Db.Rides.Where(r => Ride.OpenStatuses.Contains(r.Status))
            .OrderBy(r => r.PickupAt ?? r.CreatedAt)
            .Select(RideDto.Projection).ToListAsync();

    [HttpGet("{id:long}")]
    public async Task<ActionResult<RideDto>> Get(long id) =>
        await Db.Rides.Where(r => r.Id == id).Select(RideDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    /// <summary>
    /// New order. With callId the caller's number, client/company and phone are filled in.
    /// Company defaults (tariff, payment type, discount, signature, special requests) are copied unless sent.
    /// Coordinates are optional: missing ones are looked up from the address (400 when not found).
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<RideDto>> Create(RideRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = new Ride { CreatedById = userId, CreatedAt = DateTime.UtcNow };

        // who is calling
        if (req.CallId is long callId)
        {
            var call = await Db.Calls.Where(c => c.Id == callId)
                .Select(c => new { c.PhoneNumberId, c.PhoneNumber.Phone, c.PhoneNumber.ClientId, c.PhoneNumber.CompanyId, c.AnsweredAt })
                .FirstOrDefaultAsync();
            if (call is null) return Problem(statusCode: 400, title: "Call not found");
            r.CallId = callId;
            r.CallAnsweredAt = call.AnsweredAt;
            r.PhoneNumberId = call.PhoneNumberId;
            r.ClientId = call.ClientId;
            r.CompanyId = call.CompanyId;
            if (call.Phone != PhoneNormalizer.Anonymous) r.PassengerPhone = call.Phone;
        }
        if (await ApplyAsync(r, req, isNew: true, userId) is { } error) return error;

        Db.Rides.Add(r);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return CreatedAtAction(nameof(Get), new { id = r.Id }, (await Get(r.Id)).Value);
    }

    /// <summary>Changes an open ride (ordered, assigned or picked up, e.g. a new destination on the way); re-geocodes, re-routes and re-estimates as needed.</summary>
    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, RideRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.Include(x => x.Categories).Include(x => x.Stops).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (!Ride.OpenStatuses.Contains(r.Status)) return WrongState(r, "changed");
        if (await ApplyAsync(r, req, isNew: false, userId) is { } error) return error;
        r.UpdatedById = userId;
        r.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    // ---- status flow ----

    /// <summary>
    /// Offers the ride to a driver (and vehicle, default = the driver's default vehicle): status assigning until the dispatcher
    /// confirms (POST {id}/confirm) that the driver accepted. Also from assigning / assigned = another car.
    /// driverId null while assigning / assigned = unassign.
    /// Special requests the driver/vehicle don't meet are returned as a warning; the assignment still happens.
    /// So are expired driver / vehicle documents.
    /// </summary>
    [HttpPost("{id:long}/assign")]
    public async Task<ActionResult<AssignResult>> Assign(long id, AssignRequest req)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Ordered or RideStatus.Assigning or RideStatus.Assigned)) return WrongState(r, "assigned");

        if (req.DriverId is null)
        {
            if (!Ride.CarStatuses.Contains(r.Status)) return WrongState(r, "unassigned");
            r.Status = RideStatus.Ordered;
            r.DriverId = r.VehicleId = null;
            r.AssignedAt = null;
            r.AssignDistanceM = null;
            await Db.SaveChangesAsync();
            await notify.RideChanged(r.Id);
            return new AssignResult([], []);
        }

        var driver = await Db.Drivers.Where(d => d.Id == req.DriverId)
            .Select(d => new { d.Active, d.Blocked, d.DefaultVehicleId }).FirstOrDefaultAsync();
        if (driver is null || !driver.Active || driver.Blocked)
            return Problem(statusCode: 400, title: "Driver does not exist, is inactive or blocked");

        var vehicleId = req.VehicleId ?? driver.DefaultVehicleId;
        if (vehicleId is not null && !await Db.Vehicles.AnyAsync(v => v.Id == vehicleId && v.Active && !v.Blocked))
            return Problem(statusCode: 400, title: "Vehicle does not exist, is inactive or blocked");

        r.Status = RideStatus.Assigning;
        r.DriverId = req.DriverId;
        r.VehicleId = vehicleId;
        r.AssignedAt = DateTime.UtcNow;
        r.AssignDistanceM = await AssignDistanceAsync(r, vehicleId);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);

        var missing = await MissingSpecialRequestsAsync(id, [(req.DriverId, vehicleId)]);
        // expired documents of this driver / car: a warning like the special requests, the assignment still happens
        var expired = (await documents.FindAsync(-1, req.DriverId, vehicleId ?? 0)).ToList();
        return new AssignResult(missing[(req.DriverId, vehicleId)], expired);
    }

    /// <summary>
    /// Free cars nearest to the pickup of an ordered / assigned ride, by driving time (OSRM; straight line when routing is down).
    /// Only cars with an active, unblocked vehicle and no assigned / picked-up ride. Driver = the vehicle's active, unblocked
    /// default driver; null when it has none (the car is shown but can't be assigned with one click).
    /// </summary>
    [HttpGet("{id:long}/nearest-units")]
    public async Task<ActionResult<List<NearestUnitDto>>> NearestUnits(long id, int limit = 5, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 20);
        var r = await Db.Rides.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Ordered or RideStatus.Assigning or RideStatus.Assigned)) return WrongState(r, "assigned");
        if (r is not { PickupLat: { } plat, PickupLng: { } plng })
            return Problem(statusCode: 400, title: "The ride has no pickup coordinates");
        // all free cars, those missing a special request carry a warning (the dispatcher decides)
        var categoryIds = await Db.RideCategories.Where(rc => rc.RideId == id).Select(rc => rc.CategoryId).ToListAsync(ct);
        return await nearest.FindAsync(new GeoPoint((double)plat, (double)plng), categoryIds, onlyMatching: false, limit, ct);
    }

    /// <summary>The car to send for a waiting ride, by its stand, zone and special requests (see <see cref="CarSuggester"/>).</summary>
    [HttpGet("{id:long}/suggestion")]
    public async Task<ActionResult<CarSuggestion>> Suggestion(long id, CancellationToken ct = default)
    {
        var r = await Db.Rides.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return NotFound();
        if (r.Status is not RideStatus.Ordered) return WrongState(r, "assigned");
        if (r is not { PickupLat: { } plat, PickupLng: { } plng })
            return Problem(statusCode: 400, title: "The ride has no pickup coordinates");
        var categoryIds = await Db.RideCategories.Where(rc => rc.RideId == id).Select(rc => rc.CategoryId).ToListAsync(ct);
        return await suggester.SuggestAsync(new GeoPoint((double)plat, (double)plng), r.StandId, r.ZoneId, categoryIds, ct);
    }

    /// <summary>
    /// Route and price estimate for the order form, before the ride is saved. Tariff and discount are chosen the same way
    /// as when the ride is created: tariffId, else the company's default tariff, else the default tariff.
    /// Without routing, km / minutes / price are null.
    /// </summary>
    [HttpPost("estimate")]
    public async Task<ActionResult<EstimateResult>> Estimate(EstimateRequest req, CancellationToken ct)
    {
        var companyId = req.CompanyId ?? (req.ClientId is null ? null
            : await Db.Clients.Where(c => c.Id == req.ClientId).Select(c => c.CompanyId).FirstOrDefaultAsync(ct));
        var company = companyId is null ? null : await Db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);
        if (companyId is not null && company is null) return Problem(statusCode: 400, title: "Company not found");
        var tariff = await TariffAsync(req.TariffId, company?.DefaultTariffId);
        if (tariff is null) return Problem(statusCode: 400, title: "No tariff: send tariffId or set a default tariff");

        if (req.Stops is { Count: > RideStop.Max }) return Problem(statusCode: 400, title: "At most 3 stops");
        var points = new List<GeoPoint> { new((double)req.PickupLat!.Value, (double)req.PickupLng!.Value) };
        points.AddRange((req.Stops ?? []).Select(s => new GeoPoint((double)s.Lat, (double)s.Lng)));
        points.Add(new((double)req.DestinationLat!.Value, (double)req.DestinationLng!.Value));
        var route = await osrm.RouteAsync(points, shape: true, ct);
        var price = route is null ? null : PriceCalculator.Estimate(tariff, route.DistanceKm, company?.DiscountPercent);
        return new EstimateResult(tariff.Id, tariff.Name, company?.DiscountPercent,
            route?.DistanceKm, route?.DurationMin, price?.Min, price?.Max, route?.Shape);
    }

    [HttpPost("{id:long}/pickup")]
    public async Task<IActionResult> Pickup(long id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (!Ride.CarStatuses.Contains(r.Status)) return WrongState(r, "picked up"); // unconfirmed: the pickup confirms it
        r.Status = RideStatus.PickedUp;
        r.PickedUpAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    /// <summary>Ends the ride. Final km default to the route km; final price is computed from the tariff unless sent.</summary>
    [HttpPost("{id:long}/complete")]
    public async Task<ActionResult<RideDto>> Complete(long id, CompleteRideRequest req)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var r = await Db.Rides.Include(x => x.Tariff).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (r.Status != RideStatus.PickedUp) return WrongState(r, "completed");
        r.Status = RideStatus.Completed;
        r.CompletedAt = DateTime.UtcNow;
        r.FinalDistanceKm = req.FinalDistanceKm ?? r.RouteDistanceKm;
        r.WaitMinutes = req.WaitMinutes;
        r.FinalPrice = req.FinalPrice ?? (r.FinalDistanceKm is { } km
            ? PriceCalculator.Final(r.Tariff, km, req.WaitMinutes ?? 0, r.DiscountPercent)
            : null);
        // company / driver split frozen now: the driver's own % else the global default
        r.CommissionPercent = await Db.Drivers.Where(d => d.Id == r.DriverId).Select(d => d.CommissionPercent).FirstOrDefaultAsync()
            ?? await SettingsController.CommissionPercentAsync(Db);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return (await Get(id)).Value!;
    }

    /// <summary>Cancels an ordered, assigning or assigned ride. Not once the passenger is in the car (picked up): complete it instead.</summary>
    [HttpPost("{id:long}/cancel")]
    public async Task<IActionResult> Cancel(long id, CancelRideRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Ordered or RideStatus.Assigning or RideStatus.Assigned)) return WrongState(r, "cancelled");
        r.Status = RideStatus.Cancelled;
        r.CancelledAt = DateTime.UtcNow;
        r.CancelledById = userId;
        r.CancelReason = req.Reason;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    /// <summary>The driver arrived but the passenger didn't show up.</summary>
    [HttpPost("{id:long}/no-show")]
    public async Task<IActionResult> NoShow(long id)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (!Ride.CarStatuses.Contains(r.Status)) return WrongState(r, "marked as no-show");
        r.Status = RideStatus.NoShow;
        r.CancelledAt = DateTime.UtcNow;
        r.CancelledById = userId;
        r.CancelReason = "No show";
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    /// <summary>The offered driver accepted (by radio / phone): assigning → assigned ("Drive to target").</summary>
    [HttpPost("{id:long}/confirm")]
    public async Task<IActionResult> Confirm(long id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status != RideStatus.Assigning) return WrongState(r, "confirmed");
        r.Status = RideStatus.Assigned;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    /// <summary>
    /// Removes a finished ride (completed, cancelled, no-show): status deleted, the row stays (who / when in rides_audit).
    /// Deleted rides drop out of the dashboard, statements and caller counts; ride search still finds them.
    /// </summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:long}/delete")]
    public async Task<IActionResult> Delete(long id)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Completed or RideStatus.Cancelled or RideStatus.NoShow)) return WrongState(r, "deleted");
        r.Status = RideStatus.Deleted;
        r.UpdatedById = userId;
        r.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    /// <summary>Corrects the final price / km / waiting of a completed ride.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:long}/final")]
    public async Task<IActionResult> CorrectFinal(long id, CorrectFinalRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status != RideStatus.Completed) return WrongState(r, "corrected");
        r.FinalPrice = req.FinalPrice;
        r.FinalDistanceKm = req.FinalDistanceKm;
        r.WaitMinutes = req.WaitMinutes;
        r.UpdatedById = userId;
        r.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    // ---- special requests ----

    [HttpGet("{id:long}/categories")]
    public async Task<ActionResult<List<CategoryDto>>> GetCategories(long id)
    {
        if (!await Db.Rides.AnyAsync(r => r.Id == id)) return NotFound();
        return await Db.RideCategories.Where(rc => rc.RideId == id).Select(rc => rc.Category)
            .OrderBy(c => c.TypeId).ThenBy(c => c.Name).Select(CategoryDto.Projection).ToListAsync();
    }

    [HttpPut("{id:long}/categories")]
    public async Task<IActionResult> SetCategories(long id, List<int> categoryIds)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.Include(x => x.Categories).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (!Ride.OpenStatuses.Contains(r.Status)) return WrongState(r, "changed");
        if (await SetCategoriesAsync(r, categoryIds, userId) is { } error) return error;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    // ---- helpers ----

    /// <summary>Copies the request onto the ride: people, defaults, geocoding, route, estimate, special requests.</summary>
    private async Task<ObjectResult?> ApplyAsync(Ride r, RideRequest req, bool isNew, int userId)
    {
        // passenger and who orders
        // new ride: request values override what the call filled in; update: full replace
        var previousCompanyId = r.CompanyId;
        if (!isNew || req.ClientId is not null) r.ClientId = req.ClientId;
        if (!isNew || req.CompanyId is not null) r.CompanyId = req.CompanyId;
        if (r.ClientId is not null && r.CompanyId is null)
            r.CompanyId = await Db.Clients.Where(c => c.Id == r.ClientId).Select(c => c.CompanyId).FirstOrDefaultAsync();
        var companyChanged = isNew || r.CompanyId != previousCompanyId;

        if (!string.IsNullOrWhiteSpace(req.PassengerPhone))
        {
            r.PassengerPhone = phones.Normalize(req.PassengerPhone);
            if (r.PassengerPhone is null) return Problem(statusCode: 400, title: "Passenger phone is not a valid number");
        }
        r.PassengerName = req.PassengerName;
        r.Passengers = req.Passengers ?? 1;
        r.Source = req.Source;
        r.PickupAt = req.PickupAt?.ToUniversalTime();
        // only a pre-booking has a "send ahead" time; left out on an edit = unchanged
        if (r.PickupAt is null) r.PrebookAlertMinutes = null;
        else if (req.PrebookAlertMinutes is { } alert) r.PrebookAlertMinutes = alert;
        else r.PrebookAlertMinutes ??= await SettingsController.PrebookDefaultAsync(Db);
        r.Note = req.Note;

        // tariff, payment type, discount, signature: from the request, else the company, else the default tariff
        var company = r.CompanyId is null ? null : await Db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == r.CompanyId);
        if (r.CompanyId is not null && company is null) return Problem(statusCode: 400, title: "Company not found");
        if (companyChanged)
        {
            r.DiscountPercent = company?.DiscountPercent;
            r.SignatureRequired = company?.SignatureRequired ?? false;
        }
        var tariff = await TariffAsync(req.TariffId, companyChanged ? company?.DefaultTariffId : r.TariffId);
        if (tariff is null) return Problem(statusCode: 400, title: "No tariff: send tariffId or set a default tariff");
        r.TariffId = tariff.Id;

        r.PaymentTypeId = req.PaymentTypeId ?? (companyChanged ? company?.DefaultPaymentTypeId : r.PaymentTypeId);
        if (r.PaymentTypeId is not null)
        {
            var pt = await Db.PaymentTypes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.PaymentTypeId);
            if (pt is null) return Problem(statusCode: 400, title: "Payment type not found");
            if (r.Source == RideSource.Phone && !pt.CallCenter)
                return Problem(statusCode: 400, title: $"Payment type {pt.Code} can't be used by the call center");
        }

        // addresses → coordinates
        var pickupChanged = isNew || req.PickupAddress != r.PickupAddress || req.PickupLat is not null;
        var destinationChanged = isNew || req.DestinationAddress != r.DestinationAddress || req.DestinationLat is not null;
        r.PickupAddress = req.PickupAddress.Trim();
        r.DestinationAddress = string.IsNullOrWhiteSpace(req.DestinationAddress) ? null : req.DestinationAddress.Trim();
        if (pickupChanged)
        {
            var p = await LocateAsync(r.PickupAddress, req.PickupLat, req.PickupLng);
            if (p.Error is not null) return Problem(statusCode: 400, title: $"Pickup address not found: {r.PickupAddress}");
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
            if (chosenZone != 0 && !await Db.Zones.AnyAsync(x => x.Id == chosenZone)) return Problem(statusCode: 400, title: "Zone not found");
            r.ZoneId = chosenZone == 0 ? null : chosenZone;
        }
        // stand chosen in the order form: 0 = no stand, otherwise that stand (whatever the polygons say)
        if (req.StandId is { } chosen)
        {
            if (chosen != 0 && !await Db.Stands.AnyAsync(x => x.Id == chosen)) return Problem(statusCode: 400, title: "Stand not found");
            r.StandId = chosen == 0 ? null : chosen;
        }
        if (destinationChanged)
        {
            if (r.DestinationAddress is null) (r.DestinationLat, r.DestinationLng) = (null, null);
            else
            {
                var d = await LocateAsync(r.DestinationAddress, req.DestinationLat, req.DestinationLng);
                if (d.Error is not null) return Problem(statusCode: 400, title: $"Destination address not found: {r.DestinationAddress}");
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
                if (p.Error is not null) return Problem(statusCode: 400, title: $"Stop address not found: {address}");
                if (row is null) r.Stops.Add(new RideStop { Position = position, Address = address, Lat = p.Lat, Lng = p.Lng });
                else (row.Address, row.Lat, row.Lng) = (address, p.Lat, p.Lng);
                stopsChanged = true;
            }
            stopsChanged |= r.Stops.RemoveAll(x => x.Position > req.Stops.Count) > 0;
        }
        if (r.Stops.Count > 0 && r.DestinationAddress is null)
            return Problem(statusCode: 400, title: "Enter the destination after the stops");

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
                ? await Db.CompanyCategories.Where(cc => cc.CompanyId == company.Id).Select(cc => cc.CategoryId).ToListAsync()
                : null);
        if (categoryIds is not null && await SetCategoriesAsync(r, categoryIds, userId) is { } error) return error;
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

    private async Task<ObjectResult?> SetCategoriesAsync(Ride r, List<int> categoryIds, int userId)
    {
        var wanted = categoryIds.Distinct().ToHashSet();
        if (await Db.Categories.CountAsync(c => wanted.Contains(c.Id)) != wanted.Count)
            return Problem(statusCode: 400, title: "Unknown category id");
        r.Categories.RemoveAll(rc => !wanted.Contains(rc.CategoryId));
        foreach (var cid in wanted.Where(cid => r.Categories.All(rc => rc.CategoryId != cid)))
            r.Categories.Add(new RideCategory { CategoryId = cid, CreatedById = userId, CreatedAt = DateTime.UtcNow });
        return null;
    }

    /// <summary>
    /// Straight-line metres from the assigned car's live position (feed title = vehicle_number) to the pickup, for the
    /// pickup radius statistics. Null when the car or the pickup has no position.
    /// </summary>
    private async Task<int?> AssignDistanceAsync(Ride r, int? vehicleId)
    {
        if (vehicleId is null || r is not { PickupLat: { } plat, PickupLng: { } plng }) return null;
        var number = await Db.Vehicles.Where(v => v.Id == vehicleId).Select(v => v.VehicleNumber).FirstOrDefaultAsync();
        var unit = number is null ? null : tracker.Current.Units.FirstOrDefault(u => u.Title == number);
        return unit is null ? null
            : (int)Math.Round(new GeoPoint(unit.Lat, unit.Lng).DistanceKm(new GeoPoint((double)plat, (double)plng)) * 1000);
    }

    /// <summary>The requested tariff, else the fallback (company default / ride's current), else the default tariff.</summary>
    private async Task<Tariff?> TariffAsync(int? requested, int? fallback)
    {
        var id = requested ?? fallback
            ?? await Db.Tariffs.Where(t => t.IsDefault).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        return id is null ? null : await Db.Tariffs.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
    }

    /// <summary>
    /// Special requests of the ride that a driver / vehicle pair doesn't meet: driver categories the driver lacks,
    /// vehicle categories the vehicle lacks. One entry per distinct pair.
    /// </summary>
    private async Task<Dictionary<(int? DriverId, int? VehicleId), List<CategoryDto>>> MissingSpecialRequestsAsync(
        long rideId, IReadOnlyCollection<(int? DriverId, int? VehicleId)> pairs, CancellationToken ct = default)
    {
        var categoryIds = await Db.RideCategories.Where(rc => rc.RideId == rideId).Select(rc => rc.CategoryId).ToListAsync(ct);
        return await nearest.MissingAsync(categoryIds, pairs, ct);
    }

    private ObjectResult WrongState(Ride r, string action) =>
        Problem(statusCode: StatusCodes.Status409Conflict,
            title: $"A ride with status {SnakeCaseEnumConverter<RideStatus>.ToDb(r.Status)} can't be {action}");
}

public record RideDto(
    long Id, RideStatus Status, RideSource Source,
    long? CallId, DateTime? CallAnsweredAt, int? PhoneNumberId, int? ClientId, string? Client, int? CompanyId, string? Company,
    string? PassengerName, string? PassengerPhone, short Passengers,
    string PickupAddress, decimal? PickupLat, decimal? PickupLng,
    string? DestinationAddress, decimal? DestinationLat, decimal? DestinationLng, DateTime? PickupAt,
    int? PrebookAlertMinutes,
    decimal? RouteDistanceKm, int? RouteDurationMin,
    int TariffId, string Tariff, int? PaymentTypeId, string? PaymentType, decimal? DiscountPercent, bool SignatureRequired,
    decimal? EstimatedPriceMin, decimal? EstimatedPriceMax, decimal? FinalPrice, decimal? FinalDistanceKm, int? WaitMinutes,
    decimal? CommissionPercent, int? AssignDistanceM,
    int? ZoneId, string? Zone, int? StandId, string? Stand,
    int? DriverId, string? Driver, string? DriverNumber, int? VehicleId, string? Vehicle,
    DateTime? AssignedAt, DateTime? PickedUpAt, DateTime? CompletedAt,
    DateTime? CancelledAt, int? CancelledById, string? CancelReason, string? Note,
    List<CategoryDto> SpecialRequests,
    int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt,
    List<RideStopDto> Stops)
{
    public static readonly System.Linq.Expressions.Expression<Func<Ride, RideDto>> Projection =
        r => new RideDto(r.Id, r.Status, r.Source,
            r.CallId, r.CallAnsweredAt, r.PhoneNumberId, r.ClientId, r.Client!.Name, r.CompanyId, r.Company!.Name,
            r.PassengerName, r.PassengerPhone, r.Passengers,
            r.PickupAddress, r.PickupLat, r.PickupLng,
            r.DestinationAddress, r.DestinationLat, r.DestinationLng, r.PickupAt,
            r.PrebookAlertMinutes,
            r.RouteDistanceKm, r.RouteDurationMin,
            r.TariffId, r.Tariff.Name, r.PaymentTypeId, r.PaymentType!.Name, r.DiscountPercent, r.SignatureRequired,
            r.EstimatedPriceMin, r.EstimatedPriceMax, r.FinalPrice, r.FinalDistanceKm, r.WaitMinutes,
            r.CommissionPercent, r.AssignDistanceM,
            r.ZoneId, r.Zone!.Title, r.StandId, r.Stand!.Title,
            r.DriverId, r.Driver == null ? null : r.Driver.Name + " " + r.Driver.Surname, r.Driver!.DriverNumber,
            r.VehicleId, r.Vehicle!.Registration,
            r.AssignedAt, r.PickedUpAt, r.CompletedAt,
            r.CancelledAt, r.CancelledById, r.CancelReason, r.Note,
            r.Categories.Select(rc => new CategoryDto(rc.Category.Id, rc.Category.TypeId, rc.Category.Type.Type,
                rc.Category.Name, rc.Category.Description)).ToList(),
            r.CreatedById, r.CreatedAt, r.UpdatedById, r.UpdatedAt,
            r.Stops.OrderBy(s => s.Position).Select(s => new RideStopDto(s.Address, s.Lat, s.Lng)).ToList());
}

/// <summary>An extra stop on the way (also the request shape: lat/lng optional, looked up from the address when missing).</summary>
public record RideStopDto(
    [Required, MaxLength(300)] string Address,
    [Range(-90, 90)] decimal? Lat,
    [Range(-180, 180)] decimal? Lng);

/// <summary>A stop for the route estimate (coordinates required).</summary>
public record EstimateStop([Range(-90, 90)] decimal Lat, [Range(-180, 180)] decimal Lng);

/// <param name="CategoryIds">Special requests. Null = take the company's (new ride or other company).</param>
/// <param name="StandId">Stand picked in the order form. Null = the stand whose address area holds the pickup
/// (re-checked when the pickup changes), 0 = no stand.</param>
/// <param name="PrebookAlertMinutes">Pre-booking: minutes before pickup when it turns red in the Pre-booked list; null = the default setting.</param>
/// <param name="ZoneId">Zone picked in the order form; null = the zone polygon holding the pickup, 0 = no zone.</param>
public record RideRequest(
    long? CallId,
    RideSource Source,
    int? ClientId,
    int? CompanyId,
    [MaxLength(200)] string? PassengerName,
    [MaxLength(30)] string? PassengerPhone,
    [Range(1, 20)] short? Passengers,
    [Required, MaxLength(300)] string PickupAddress,
    [Range(-90, 90)] decimal? PickupLat,
    [Range(-180, 180)] decimal? PickupLng,
    [MaxLength(300)] string? DestinationAddress,
    [Range(-90, 90)] decimal? DestinationLat,
    [Range(-180, 180)] decimal? DestinationLng,
    DateTime? PickupAt,
    int? TariffId,
    int? PaymentTypeId,
    List<int>? CategoryIds,
    string? Note,
    int? StandId = null,
    int? ZoneId = null,
    [Range(0, 1440)] int? PrebookAlertMinutes = null,
    List<RideStopDto>? Stops = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (Stops is { Count: > RideStop.Max })
            yield return new("At most 3 stops", [nameof(Stops)]); // = RideStop.Max (catalog text)
        if (Stops?.Any(s => string.IsNullOrWhiteSpace(s.Address)) == true)
            yield return new("Every stop needs an address", [nameof(Stops)]);
        if (Stops?.Any(s => (s.Lat is null) != (s.Lng is null)) == true)
            yield return new("Send both Lat and Lng of a stop or neither", [nameof(Stops)]);
        if (Stops is { Count: > 0 } && string.IsNullOrWhiteSpace(DestinationAddress))
            yield return new("Enter the destination after the stops", [nameof(DestinationAddress)]);
        if ((PickupLat is null) != (PickupLng is null))
            yield return new("Send both PickupLat and PickupLng or neither", [nameof(PickupLat)]);
        if ((DestinationLat is null) != (DestinationLng is null))
            yield return new("Send both DestinationLat and DestinationLng or neither", [nameof(DestinationLat)]);
        if (DestinationLat is not null && string.IsNullOrWhiteSpace(DestinationAddress))
            yield return new("DestinationAddress is required with destination coordinates", [nameof(DestinationAddress)]);
    }
}

public record AssignRequest(int? DriverId, int? VehicleId);

/// <param name="MissingSpecialRequests">Ride categories the assigned driver / vehicle don't have (a warning).</param>
/// <param name="ExpiredDocuments">Expired current documents of the assigned driver and vehicle (warning only).</param>
public record AssignResult(List<CategoryDto> MissingSpecialRequests, List<ExpiringDocumentDto> ExpiredDocuments);

/// <param name="DistanceKm">Driving km to the pickup (straight line when ByRoad = false).</param>
/// <param name="EtaMin">Driving minutes to the pickup; null when routing is down or found no route.</param>
public record NearestUnitDto(int FeedId, string Title, double Lat, double Lng, short Heading,
    UnitVehicle Vehicle, UnitDriver? Driver, decimal DistanceKm, int? EtaMin, bool ByRoad,
    List<CategoryDto> MissingSpecialRequests);

/// <param name="CompanyId">Company ordering; else the client's company. Gives the default tariff and discount.</param>
public record EstimateRequest(
    [Required, Range(-90, 90)] decimal? PickupLat,
    [Required, Range(-180, 180)] decimal? PickupLng,
    [Required, Range(-90, 90)] decimal? DestinationLat,
    [Required, Range(-180, 180)] decimal? DestinationLng,
    int? TariffId,
    int? CompanyId,
    int? ClientId,
    List<EstimateStop>? Stops = null);

/// <param name="Shape">Route line as [lat, lng] points for the map.</param>
public record EstimateResult(int TariffId, string Tariff, decimal? DiscountPercent,
    decimal? DistanceKm, int? DurationMin, decimal? PriceMin, decimal? PriceMax, List<double[]>? Shape);

public record CompleteRideRequest(
    [Range(0, 10000)] decimal? FinalDistanceKm,
    [Range(0, 10000)] int? WaitMinutes,
    [Range(0, 100000)] decimal? FinalPrice);

public record CancelRideRequest([MaxLength(300)] string? Reason);

public record CorrectFinalRequest(
    [Range(0, 10000)] decimal? FinalDistanceKm,
    [Range(0, 10000)] int? WaitMinutes,
    [Range(0, 100000)] decimal FinalPrice);
