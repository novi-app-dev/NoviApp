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
/// The driver app's rides (user's choices: the driver moves his ride on himself — Arrived → Start → End with the
/// taximeter price — street pickups, earnings + history). Every call is for the driver in the token; a ride that is
/// not his answers 404, a step in the wrong status 409. Dispatchers can still do every step on the board.
/// </summary>
[Route("api/driver")]
[Authorize(Policy = Policies.Driver)]
public class DriverRidesController(TaxiDbContext db, HistoryDbContext history, RideSteps steps, RideEditor editor,
    ShiftService shifts, NominatimClient nominatim, RideRatings ratings, DispatchNotifier notify, IConfiguration config)
    : ApiControllerBase(db)
{
    private int DriverId => int.Parse(User.FindFirst(Claims.UserId)!.Value);

    private static readonly RideStatus[] Current = [RideStatus.Assigned, RideStatus.PickedUp];

    /// <summary>His accepted rides still under way (assigned / picked up), oldest first: what the ride screen shows.</summary>
    [HttpGet("rides/current")]
    public Task<List<DriverRideDto>> CurrentRides() =>
        Query().Where(r => r.DriverId == DriverId && Current.Contains(r.Status)).OrderBy(r => r.AssignedAt).Select(Projection).ToListAsync();

    /// <summary>One of his rides (any status), e.g. to show the summary after finishing.</summary>
    [HttpGet("rides/{id:long}")]
    public async Task<ActionResult<DriverRideDto>> Ride(long id) =>
        await Query().Where(r => r.Id == id && r.DriverId == DriverId).Select(Projection).FirstOrDefaultAsync() is { } d ? d : NotFound();

    /// <summary>At the pickup, waiting for the passenger (assigned rides only; the customer's chat gets "Your taxi is here").</summary>
    [HttpPost("rides/{id:long}/arrived")]
    public Task<ActionResult<DriverRideDto>> Arrived(long id) => StepAsync(id, r => steps.ArrivedAsync(r));

    /// <summary>Passenger in the car.</summary>
    [HttpPost("rides/{id:long}/start")]
    public Task<ActionResult<DriverRideDto>> Start(long id) => StepAsync(id, r => steps.PickupAsync(r));

    /// <summary>Ride ends with the taximeter price (commission, VAT and the ride email as when the dispatcher completes).</summary>
    [HttpPost("rides/{id:long}/finish")]
    public Task<ActionResult<DriverRideDto>> Finish(long id, FinishRideRequest req) =>
        StepAsync(id, async r =>
        {
            // the passenger may pay differently than ordered (card instead of cash): the driver confirms it here
            if (req.PaymentTypeId is { } paymentTypeId && paymentTypeId != r.PaymentTypeId)
            {
                if (r.Status != RideStatus.PickedUp) return RideSteps.WrongState(r, "completed");
                if (r.CompanyId is { } companyId && await Db.Companies.AnyAsync(c => c.Id == companyId && c.DelayedPayment))
                    return "The company pays this ride by invoice";
                if (!await Db.PaymentTypes.AnyAsync(p => p.Id == paymentTypeId && p.User))
                    return "This payment type can't be chosen in the app";
                r.PaymentTypeId = paymentTypeId;
            }
            return await steps.CompleteAsync(r, req.FinalPrice);
        }, withTariff: true);

    /// <summary>Payment types the driver can choose at End ride (those meant for customers: cash, card …).</summary>
    [HttpGet("payment-types")]
    public Task<List<DriverPaymentTypeDto>> PaymentTypes() =>
        Db.PaymentTypes.Where(p => p.User).OrderBy(p => p.Id).Select(p => new DriverPaymentTypeDto(p.Id, p.Code, p.Name)).ToListAsync();

    /// <summary>The passenger didn't come: only after Arrived and <see cref="RideSteps.NoShowWait"/> of waiting.</summary>
    [HttpPost("rides/{id:long}/no-show")]
    public Task<ActionResult<DriverRideDto>> NoShow(long id) => StepAsync(id, r =>
        r.Status == RideStatus.Assigned && (r.ArrivedAt is not { } at || DateTime.UtcNow - at < RideSteps.NoShowWait)
            ? Task.FromResult<string?>($"Wait at least {(int)RideSteps.NoShowWait.TotalMinutes} min after arriving before reporting a no-show")
            : steps.NoShowAsync(r, null));

    /// <summary>
    /// The passenger says where to go (street rides start without a destination; a passenger may also change it):
    /// only with the passenger in the car. The dispatcher's board shows the new destination.
    /// </summary>
    [HttpPost("rides/{id:long}/destination")]
    public async Task<ActionResult<DriverRideDto>> Destination(long id, DestinationRequest req)
    {
        var result = await StepAsync(id, async r =>
        {
            if (r.Status != RideStatus.PickedUp) return RideSteps.WrongState(r, "changed");
            r.DestinationAddress = Cut(req.Address, 300);
            r.DestinationLat = req.Lat;
            r.DestinationLng = req.Lng;
            await Db.SaveChangesAsync();
            return null;
        });
        if (result.Value is not null) await notify.RideChanged(id);
        return result;
    }

    /// <summary>Address search for the destination (places first, then the map), like the dispatcher's order form.</summary>
    [HttpGet("places")]
    public async Task<List<GeoPlace>> Places([Required, MinLength(2)] string q, CancellationToken ct) =>
        await GeoController.SearchPlacesAsync(Db, nominatim, q, 6, ct);

    /// <summary>
    /// A customer stopped the car on the street (user's choice: in the first version): a new ride, source Street, picked
    /// up now at the car's position, with his car and the cash payment type. Only while logged in to a car and without
    /// another ride under way.
    /// </summary>
    [HttpPost("rides/street")]
    public async Task<ActionResult<DriverRideDto>> Street(StreetRideRequest req, CancellationToken ct)
    {
        if (await shifts.RunningAsync(DriverId) is not { } shift)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "No running shift. Log in to a car first.");
        if (await Db.Rides.AnyAsync(r => r.DriverId == DriverId && r.Status == RideStatus.PickedUp, ct))
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Finish the ride under way first");
        var state = await Db.UnitStates.AsNoTracking().FirstOrDefaultAsync(s => s.VehicleId == shift.VehicleId, ct);
        var lat = req.Lat ?? state?.Lat;
        var lng = req.Lng ?? state?.Lng;
        if (lat is null || lng is null) return Problem(statusCode: 400, title: "Your position is not known yet");

        var adminId = await Db.Users.Where(u => u.Role.Name == Roles.Administrator && u.DisabledAt == null)
            .OrderBy(u => u.Id).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (adminId is null) return Problem(statusCode: 409, title: "No active administrator");
        var place = await nominatim.ReverseAsync(new GeoPoint((double)lat, (double)lng), ct);
        var pickup = place is null ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{lat:0.00000}, {lng:0.00000}")
            : Services.Bots.ChatBotEngine.Short(place.DisplayName);
        var cash = await Db.PaymentTypes.Where(p => p.Code == "CASH").Select(p => (int?)p.Id).FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var r = new Ride { CreatedById = adminId.Value, CreatedAt = now };
        var request = new RideRequest(null, RideSource.Street, null, null, null, null, 1, Cut(pickup, 300), lat, lng,
            Cut(req.DestinationAddress, 300), req.DestinationLat, req.DestinationLng, null, null, cash, null, "Street pickup");
        if (await editor.ApplyAsync(r, request, isNew: true, adminId.Value) is { } error) return Problem(statusCode: 400, title: error);
        r.Status = RideStatus.PickedUp;
        r.DriverId = DriverId;
        r.VehicleId = shift.VehicleId;
        r.AssignedAt = r.PickedUpAt = now;
        Db.Rides.Add(r);
        await Db.SaveChangesAsync(ct);
        await notify.RideChanged(r.Id);
        return (await Ride(r.Id)).Value!;
    }

    /// <summary>
    /// His completed rides in local days from..to (default today), live and archived: totals (earned = final prices,
    /// cash / card / invoice by payment type code, commission) and per day.
    /// </summary>
    [HttpGet("earnings")]
    public async Task<DriverEarningsDto> Earnings(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rides = await FinishedAsync(from, to, ct);
        var done = rides.Where(r => r.Status == RideStatus.Completed).ToList();
        var monthly = await Db.Drivers.Where(d => d.Id == DriverId).Select(d => d.MonthlyPayment).SingleAsync(ct);
        return new DriverEarningsDto(done.Count, Sum(done), Sum(done.Where(r => r.PaymentCode == "CASH")),
            Sum(done.Where(r => r.PaymentCode == "CARD")), Sum(done.Where(r => r.PaymentCode == "INV")),
            done.Sum(r => r.CommissionAmount ?? 0), monthly, rides.Count(r => r.Status == RideStatus.NoShow),
            [.. done.GroupBy(r => DateOnly.FromDateTime(ToLocal(r.At))).OrderBy(g => g.Key)
                .Select(g => new DriverDayDto(g.Key, g.Count(), Sum(g)))]);
    }

    /// <summary>His finished rides (completed / no-show / cancelled after he got them) in local days from..to, newest first.</summary>
    [HttpGet("rides")]
    public async Task<List<DriverRideLineDto>> History(DateOnly? from, DateOnly? to, CancellationToken ct) =>
        [.. (await FinishedAsync(from, to, ct)).OrderByDescending(r => r.At)];

    /// <summary>His rating: average stars, count and the latest comments.</summary>
    [HttpGet("rating")]
    public Task<DriverRatingsDto> Rating(CancellationToken ct) => ratings.DriverAsync(DriverId, ct);

    /// <summary>His car's place in a stand queue; 204 when the car waits at no stand.</summary>
    /// <summary>The app's settings from admin "Driver app" (which lists to show); the app re-reads them every minute.</summary>
    [HttpGet("settings")]
    public Task<DriverAppSetting> Settings() => DriverAppSettings.LoadAsync(Db);

    [HttpGet("stand")]
    public async Task<ActionResult<DriverStandDto>> Stand([FromServices] MapAreas areas, [FromServices] StandQueue queue,
        [FromServices] UnitTracker tracker, CancellationToken ct)
    {
        if (await shifts.RunningAsync(DriverId) is not { } shift) return NoContent();
        var number = await Db.Vehicles.Where(v => v.Id == shift.VehicleId).Select(v => v.VehicleNumber).FirstOrDefaultAsync(ct);
        foreach (var s in await StandsController.QueuesAsync(Db, areas, queue, tracker, ct))
            if (s.Cars.FirstOrDefault(c => c.Title == number) is { } car)
                return new DriverStandDto(s.StandId, s.Title, car.Position, s.Cars.Count);
        return NoContent();
    }

    /// <summary>
    /// Every stand with the cars waiting in its queue (in order), for the app's "Stands" screen. Drivers see each
    /// other's car number, name and waiting time, never phone numbers; <c>Mine</c> marks his own car.
    /// </summary>
    /// <summary>Heat map of busy areas (hexagon centres + level 1–3, see DemandMap); 403 while the admin switch is off.</summary>
    [HttpGet("heatmap")]
    public async Task<ActionResult<HeatMapDto>> HeatMap([FromServices] DemandMap demand, CancellationToken ct)
    {
        if (!(await DriverAppSettings.LoadAsync(Db)).HeatMap) return Problem(statusCode: 403, title: "The heat map is turned off");
        return await demand.GetAsync(ct);
    }

    [HttpGet("stands")]
    public async Task<ActionResult<List<DriverStandQueueDto>>> Stands([FromServices] MapAreas areas, [FromServices] StandQueue queue,
        [FromServices] UnitTracker tracker, CancellationToken ct)
    {
        if (!(await DriverAppSettings.LoadAsync(Db)).ShowStands) return Problem(statusCode: 403, title: "The stands list is turned off");
        var mine = await MyCarNumberAsync(ct);
        var snap = await areas.GetAsync(ct);
        return (await StandsController.QueuesAsync(Db, areas, queue, tracker, ct))
            .Select(s => new DriverStandQueueDto(s.StandId, s.Title, s.Cars
                .Select(c => new DriverQueuedCarDto(c.Position, c.Vehicle?.VehicleNumber ?? c.Title, c.Driver?.Name,
                    c.Driver?.DriverNumber, c.WaitingMin, mine != null && c.Title == mine)).ToList()) { Center = CenterOf(snap.StandLocation(s.StandId)) })
            .OrderByDescending(s => s.Cars.Count).ThenBy(s => s.Title).ToList();
    }

    /// <summary>
    /// Every zone with the free cars inside it in arrival order (<see cref="ZoneQueue"/>, user's choice); cars waiting
    /// on a stand count too and carry the stand's name.
    /// </summary>
    [HttpGet("zones")]
    public async Task<ActionResult<List<DriverStandQueueDto>>> Zones([FromServices] MapAreas areas, [FromServices] ZoneQueue zones,
        [FromServices] StandQueue stands, [FromServices] UnitTracker tracker, CancellationToken ct)
    {
        var settings = await DriverAppSettings.LoadAsync(Db);
        if (!settings.ShowZones) return Problem(statusCode: 403, title: "The zones list is turned off");
        var snap = await areas.GetAsync(ct);
        var standOf = stands.Current().GroupBy(e => e.FeedId)
            .ToDictionary(g => g.Key, g => snap.StandLocation(g.First().StandId)?.Title);
        var mine = await MyCarNumberAsync(ct);
        // free cars in line (admin "Show free cars"), else empty lines
        var free = settings.ZoneFreeCars
            ? await StandsController.ListAsync(Db, snap.Zones, zones.Current(), tracker, ct)
            : snap.Zones.Select(z => new StandQueueDto(z.Id, z.Title, [])).ToList();
        // busy cars (admin "Show busy cars"): on the way to the customer or with the customer, by where they are now
        var busy = new Dictionary<int, List<DriverBusyCarDto>>();
        if (settings.ZoneBusyCars)
        {
            var units = tracker.Current.Units
                .Where(u => UnitStatuses.FromFeed(u.Status) is UnitStatus.ToCustomer or UnitStatus.WithCustomer).ToList();
            foreach (var m in units.Count == 0 ? [] : await UnitMatcher.MatchAsync(Db, units, ct))
            {
                if (m.Vehicle is null || m.VehicleBlocked || MapAreas.First(snap.Zones, m.Unit.Lat, m.Unit.Lng) is not { } zone) continue;
                var driver = m.Drivers.FirstOrDefault(d => !d.Blocked)?.Driver;
                (busy.TryGetValue(zone.Id, out var list) ? list : busy[zone.Id] = []).Add(new DriverBusyCarDto(
                    m.Vehicle.VehicleNumber, driver?.Name, driver?.DriverNumber, UnitStatuses.FromFeed(m.Unit.Status).ToString(),
                    mine != null && m.Unit.Title == mine));
            }
        }
        return free
            .Select(z => new DriverStandQueueDto(z.StandId, z.Title, z.Cars
                .Select(c => new DriverQueuedCarDto(c.Position, c.Vehicle?.VehicleNumber ?? c.Title, c.Driver?.Name,
                    c.Driver?.DriverNumber, c.WaitingMin, mine != null && c.Title == mine, standOf.GetValueOrDefault(c.FeedId))).ToList(),
                busy.GetValueOrDefault(z.StandId)?.OrderBy(b => b.Car).ToList() ?? []) { Center = CenterOf(snap.Zone(z.StandId)) })
            .OrderByDescending(z => z.Cars.Count + (z.Busy?.Count ?? 0)).ThenBy(z => z.Title).ToList();
    }

    /// <summary>Middle of an area (average of its corners) for the app's "nearest first" order.</summary>
    private static GeoPoint? CenterOf(MapAreas.Area? area) =>
        area is { Polygon.Length: > 0 } a && Polygons.Center(a.Polygon) is var (lat, lon) ? new GeoPoint(lat, lon) : null;

    private async Task<string?> MyCarNumberAsync(CancellationToken ct) =>
        await shifts.RunningAsync(DriverId) is { } shift
            ? await Db.Vehicles.Where(v => v.Id == shift.VehicleId).Select(v => v.VehicleNumber).FirstOrDefaultAsync(ct)
            : null;

    /// <summary>
    /// Route for the app's map: points = "lat,lng;lat,lng;…" (2–6, e.g. car → pickup or car → stops → destination);
    /// distance, minutes and the line. 503 when routing is off or finds nothing.
    /// </summary>
    [HttpGet("route")]
    public async Task<ActionResult<GeoRoute>> Route([FromQuery, Required] string points, [FromServices] OsrmClient osrm, CancellationToken ct)
    {
        var list = new List<GeoPoint>();
        foreach (var part in points.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var xy = part.Split(',');
            if (xy.Length != 2
                || !double.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lat)
                || !double.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lng)
                || lat is < -90 or > 90 || lng is < -180 or > 180)
                return Problem(statusCode: 400, title: "Points must be lat,lng;lat,lng");
            list.Add(new GeoPoint(lat, lng));
        }
        if (list.Count is < 2 or > 6) return Problem(statusCode: 400, title: "Points must be lat,lng;lat,lng");
        return await osrm.RouteAsync(list, shape: true, ct) is { } route ? route : StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    // ---- helpers ----

    private IQueryable<Ride> Query() => Db.Rides.AsNoTracking();

    private async Task<ActionResult<DriverRideDto>> StepAsync(long id, Func<Ride, Task<string?>> step, bool withTariff = false)
    {
        var q = Db.Rides.AsQueryable();
        if (withTariff) q = q.Include(r => r.Tariff);
        var r = await q.FirstOrDefaultAsync(x => x.Id == id && x.DriverId == DriverId);
        if (r is null) return NotFound();
        if (await step(r) is { } error) return Problem(statusCode: StatusCodes.Status409Conflict, title: error);
        return (await Ride(id)).Value!;
    }

    private record Finished(long Id, RideStatus Status, DateTime At, string? Pickup, string? Destination, decimal? Price,
        string? PaymentCode, string? PaymentType, decimal? CommissionAmount, bool Archived);

    private async Task<List<DriverRideLineDto>> FinishedAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(ToLocal(DateTime.UtcNow));
        var start = ToUtc(from ?? today);
        var end = ToUtc((to ?? from ?? today).AddDays(1));
        var driverId = DriverId;
        var finished = new[] { RideStatus.Completed, RideStatus.NoShow, RideStatus.Cancelled };
        var live = await Db.Rides.AsNoTracking()
            .Where(r => r.DriverId == driverId && finished.Contains(r.Status)
                        && (r.CompletedAt ?? r.CancelledAt) >= start && (r.CompletedAt ?? r.CancelledAt) < end)
            .Select(r => new DriverRideLineDto(r.Id, r.Status, (r.CompletedAt ?? r.CancelledAt)!.Value, r.PickupAddress,
                r.DestinationAddress, r.FinalPrice, r.PaymentType == null ? null : r.PaymentType.Code,
                r.PaymentType == null ? null : r.PaymentType.Name, r.CommissionAmount, r.Source))
            .ToListAsync(ct);
        var codes = await Db.PaymentTypes.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var archived = await history.Rides.AsNoTracking()
            .Where(r => r.DriverId == driverId && finished.Contains(r.Status)
                        && (r.CompletedAt ?? r.CancelledAt) >= start && (r.CompletedAt ?? r.CancelledAt) < end)
            .Select(r => new { r.Id, r.Status, At = (r.CompletedAt ?? r.CancelledAt)!.Value, r.PickupAddress, r.DestinationAddress,
                r.FinalPrice, r.PaymentTypeId, r.PaymentTypeName, r.CommissionAmount, r.Source })
            .ToListAsync(ct);
        var ids = live.Select(r => r.Id).ToHashSet();
        return [.. live, .. archived.Where(r => !ids.Contains(r.Id)).Select(r => new DriverRideLineDto(r.Id, r.Status, r.At,
            r.PickupAddress, r.DestinationAddress, r.FinalPrice, r.PaymentTypeId is { } p ? codes.GetValueOrDefault(p) : null,
            r.PaymentTypeName, r.CommissionAmount, r.Source))];
    }

    private static decimal Sum(IEnumerable<DriverRideLineDto> rides) => rides.Sum(r => r.Price ?? 0);

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    private string TimeZone => config["Stats:TimeZone"] is { Length: > 0 } tz ? tz : "Europe/Ljubljana";

    private DateTime ToUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var tz)
            ? TimeZoneInfo.ConvertTimeToUtc(local, tz)
            : DateTime.SpecifyKind(local, DateTimeKind.Utc);
    }

    private DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var tz)
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz)
            : utc;

    private static readonly System.Linq.Expressions.Expression<Func<Ride, DriverRideDto>> Projection = r => new DriverRideDto(
        r.Id, r.Status, r.Source, r.PickupAddress, r.PickupLat, r.PickupLng,
        r.Stops.OrderBy(s => s.Position).Select(s => new RideStopDto(s.Address, s.Lat, s.Lng)).ToList(),
        r.DestinationAddress, r.DestinationLat, r.DestinationLng, r.PickupAt, r.Passengers, r.PassengerName, r.PassengerPhone,
        r.Note, r.PaymentType == null ? null : r.PaymentType.Name, r.PaymentType == null ? null : r.PaymentType.Code,
        r.Company == null ? null : r.Company.Name, r.Company != null && r.Company.DelayedPayment,
        r.EstimatedPriceMin, r.EstimatedPriceMax, r.RouteDistanceKm, r.RouteDurationMin,
        r.Categories.Select(c => c.Category.Name).ToList(),
        r.Vehicle == null ? null : r.Vehicle.VehicleNumber, r.AssignedAt, r.ArrivedAt, r.PickedUpAt, r.CompletedAt,
        r.FinalPrice, r.CommissionAmount);
}

/// <param name="FinalPrice">The taximeter amount (with VAT, after any discount).</param>
public record DestinationRequest([Required, MaxLength(300)] string? Address, [Required, Range(-90, 90)] decimal? Lat,
    [Required, Range(-180, 180)] decimal? Lng);

/// <param name="PaymentTypeId">How the passenger paid; null = as ordered.</param>
public record FinishRideRequest([Required, Range(0, 100000)] decimal? FinalPrice, int? PaymentTypeId = null);

public record DriverPaymentTypeDto(int Id, string Code, string Name);

/// <param name="Lat">The car's position; null = the last heartbeat's.</param>
public record StreetRideRequest([Range(-90, 90)] decimal? Lat, [Range(-180, 180)] decimal? Lng,
    [MaxLength(300)] string? DestinationAddress, [Range(-90, 90)] decimal? DestinationLat, [Range(-180, 180)] decimal? DestinationLng);

/// <summary>A ride as the driver app shows it (the passenger's phone: his ride).</summary>
/// <param name="CompanyInvoice">The company pays by invoice later (delayed payment): no money from the passenger.</param>
public record DriverRideDto(long Id, RideStatus Status, RideSource Source, string PickupAddress, decimal? PickupLat, decimal? PickupLng,
    List<RideStopDto> Stops, string? DestinationAddress, decimal? DestinationLat, decimal? DestinationLng, DateTime? PickupAt,
    short Passengers, string? PassengerName, string? PassengerPhone, string? Note, string? PaymentType, string? PaymentCode,
    string? Company, bool CompanyInvoice, decimal? EstimatedPriceMin, decimal? EstimatedPriceMax, decimal? RouteDistanceKm,
    int? RouteDurationMin, List<string> SpecialRequests, string? Vehicle, DateTime? AssignedAt, DateTime? ArrivedAt,
    DateTime? PickedUpAt, DateTime? CompletedAt, decimal? FinalPrice, decimal? CommissionAmount);

/// <param name="At">Completed (or cancelled / no-show) time, UTC.</param>
public record DriverRideLineDto(long Id, RideStatus Status, DateTime At, string? Pickup, string? Destination, decimal? Price,
    string? PaymentCode, string? PaymentType, decimal? CommissionAmount, RideSource Source);

/// <param name="MonthlyPayment">He pays a monthly fee instead of a commission per ride.</param>
public record DriverEarningsDto(int Rides, decimal Earned, decimal Cash, decimal Card, decimal Invoice, decimal Commission,
    bool MonthlyPayment, int NoShows, List<DriverDayDto> Days);

public record DriverDayDto(DateOnly Day, int Rides, decimal Earned);

/// <param name="Position">1 = next car out of the stand.</param>
public record DriverStandDto(int StandId, string Stand, int Position, int Cars);
public record DriverStandQueueDto(int StandId, string Title, List<DriverQueuedCarDto> Cars, List<DriverBusyCarDto>? Busy = null)
{
    /// <summary>Middle of the stand / zone polygon (lat, lng), for sorting by air distance in the app.</summary>
    public GeoPoint? Center { get; init; }
}
/// <param name="Status">ToCustomer or WithCustomer.</param>
public record DriverBusyCarDto(string Car, string? Driver, string? DriverNumber, string Status, bool Mine);
public record DriverQueuedCarDto(int Position, string Car, string? Driver, string? DriverNumber, int WaitingMin, bool Mine, string? Stand = null);
