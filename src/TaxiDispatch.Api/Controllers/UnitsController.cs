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

/// <summary>Live car positions (fleet feed, refreshed every few seconds) and their saved track, for the map.</summary>
public class UnitsController(TaxiDbContext db, UnitTracker tracker, IConfiguration config) : ApiControllerBase(db)
{
    /// <summary>
    /// All cars from the feed with the matched vehicle (vehicle_number = feed title), its driver(s) and current ride.
    /// <c>feedOk = false</c>: the feed is down, positions are the last known ones. <c>categoryIds</c> = the vehicle's
    /// categories plus those of its driver(s) (the map's category filter).
    /// </summary>
    [HttpGet]
    public async Task<UnitsResponse> GetAll(CancellationToken ct)
    {
        var snap = tracker.Current;
        var matched = await UnitMatcher.MatchAsync(Db, snap.Units, ct);

        // categories of the vehicle + its driver(s), for the map's category filter
        var vehicleIds = matched.Where(m => m.Vehicle != null).Select(m => m.Vehicle!.Id).Distinct().ToList();
        var driverIds = matched.SelectMany(m => m.Drivers).Select(d => d.Driver.Id).Distinct().ToList();
        var vehicleCats = (await Db.VehicleCategories.AsNoTracking().Where(vc => vehicleIds.Contains(vc.VehicleId))
            .Select(vc => new { vc.VehicleId, vc.CategoryId }).ToListAsync(ct)).ToLookup(x => x.VehicleId, x => x.CategoryId);
        var driverCats = (await Db.DriverCategories.AsNoTracking().Where(dc => driverIds.Contains(dc.DriverId))
            .Select(dc => new { dc.DriverId, dc.CategoryId }).ToListAsync(ct)).ToLookup(x => x.DriverId, x => x.CategoryId);
        // who is logged in to each car (driver app car login), for the popup and the dispatcher's "End shift"
        var shifts = await Db.DriverShifts.AsNoTracking().Where(s => s.EndedAt == null && vehicleIds.Contains(s.VehicleId))
            .Select(s => new { s.VehicleId, Dto = new UnitShift(s.Id, s.DriverId, s.Driver.Name + " " + s.Driver.Surname, s.StartedAt, s.PauseStartedAt) })
            .ToDictionaryAsync(s => s.VehicleId, s => s.Dto, ct);

        var units = matched
            .Select(m => new UnitDto(m.Unit.FeedId, m.Unit.Title, m.Unit.Lat, m.Unit.Lng, m.Unit.Heading, m.Unit.Status,
                UnitStatuses.Name(m.Unit.Status), m.Vehicle, m.Drivers.Select(d => d.Driver).ToList(), m.Ride,
                (m.Vehicle is null ? Enumerable.Empty<int>() : vehicleCats[m.Vehicle.Id])
                    .Concat(m.Drivers.SelectMany(d => driverCats[d.Driver.Id])).Distinct().Order().ToList(),
                m.Vehicle is null ? null : shifts.GetValueOrDefault(m.Vehicle.Id)) { FromApp = AppUnits.IsAppUnit(m.Unit) })
            .OrderBy(u => u.Title.Length).ThenBy(u => u.Title).ToList();

        return new UnitsResponse(snap.FeedOk, snap.FetchedAt, snap.FailingSince, units);
    }

    /// <summary>
    /// For the order form, before a ride exists: free cars nearest to a point by driving time that meet ALL the given
    /// special requests (driver categories on the default driver, vehicle categories on the vehicle). The first one with
    /// a driver is the car the dispatcher would most likely assign.
    /// </summary>
    [HttpGet("nearest")]
    public async Task<List<NearestUnitDto>> Nearest([Range(-90, 90)] double lat, [Range(-180, 180)] double lng,
        [FromQuery] int[]? categoryIds, [FromServices] NearestUnitFinder finder, int limit = 3, CancellationToken ct = default) =>
        await finder.FindAsync(new GeoPoint(lat, lng), categoryIds ?? [], onlyMatching: true, Math.Clamp(limit, 1, 10), ct);

    /// <summary>
    /// For the order form: the car to send (stand queue → backup stand → zone → backup zones → nearest, see
    /// <see cref="CarSuggester"/>). standId / zoneId: null = from the pickup's polygons, 0 = none (the form's drop-downs).
    /// </summary>
    [HttpGet("suggest")]
    public async Task<CarSuggestion> Suggest([Range(-90, 90)] double lat, [Range(-180, 180)] double lng, int? standId, int? zoneId,
        [FromQuery] int[]? categoryIds, [FromServices] CarSuggester suggester, [FromServices] MapAreas areas,
        CancellationToken ct = default)
    {
        if (standId is null || zoneId is null)
        {
            var (zone, stand) = await areas.LocateAsync(lat, lng, ct);
            standId ??= stand?.Id;
            zoneId ??= zone?.Id;
        }
        return await suggester.SuggestAsync(new GeoPoint(lat, lng), standId is 0 ? null : standId, zoneId is 0 ? null : zoneId,
            categoryIds ?? [], ct);
    }

    /// <summary>
    /// Route of one car (car number = feed title; typed lower case also finds D1) between from and to, oldest first, for the map window's
    /// route view. At most 24 hours at once; positions are kept Units:TrackKeepDays (30). Empty when the car didn't report.
    /// </summary>
    [HttpGet("route")]
    public async Task<ActionResult<List<RoutePoint>>> Route([Required, MaxLength(50)] string car, DateTime from, DateTime to,
        CancellationToken ct)
    {
        var start = from.ToUniversalTime();
        var end = to.ToUniversalTime();
        if (start >= end) return Problem(statusCode: 400, title: "from must be before to");
        if (end - start > TimeSpan.FromHours(24)) return Problem(statusCode: 400, title: "At most 24 hours of track");
        var keepDays = config.GetValue("Units:TrackKeepDays", 30);
        if (start < DateTime.UtcNow.AddDays(-keepDays))
            return Problem(statusCode: 400, title: $"Car positions are only kept for {keepDays} days");

        var title = car.Trim();
        var upper = title.ToUpperInvariant();   // feed titles are numbers or upper case (D1); both forms use the index
        return await Db.UnitPositions.AsNoTracking()
            .Where(p => p.RecordedAt >= start && p.RecordedAt <= end
                && (p.UnitTitle == title || p.UnitTitle == upper))
            .OrderBy(p => p.RecordedAt)
            .Select(p => new RoutePoint(p.RecordedAt, p.Lat, p.Lng, p.Status, p.Heading))
            .ToListAsync(ct);
    }

    /// <summary>Saved positions of one feed unit, oldest first. Default: the last hour; at most 24 hours.</summary>
    [HttpGet("{feedId:int}/track")]
    public async Task<ActionResult<List<TrackPoint>>> Track(int feedId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var end = (to ?? DateTime.UtcNow).ToUniversalTime();
        var start = (from ?? end.AddHours(-1)).ToUniversalTime();
        if (start > end) return Problem(statusCode: 400, title: "from must be before to");
        if (end - start > TimeSpan.FromHours(24)) return Problem(statusCode: 400, title: "At most 24 hours of track");

        return await Db.UnitPositions.AsNoTracking()
            .Where(p => p.FeedUnitId == feedId && p.RecordedAt >= start && p.RecordedAt <= end)
            .OrderBy(p => p.RecordedAt)
            .Select(p => new TrackPoint(p.RecordedAt, p.Lat, p.Lng, p.Heading, p.Status))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Busy areas for the dispatcher's map (user's request: the drivers' heat map on the dispatcher map too): the same
    /// hexagons and levels as GET /api/driver/heatmap (DemandMap), any staff, not tied to the driver app switch.
    /// </summary>
    [HttpGet("heatmap")]
    public Task<HeatMapDto> HeatMap([FromServices] DemandMap demand, CancellationToken ct) => demand.GetAsync(ct);

    /// <summary>
    /// Map tiles and the starting point of every map (Map:TileUrl, Map:Attribution, Map:Center = "lat,lng" of the
    /// installation's city; an empty map opens there).
    /// </summary>
    [HttpGet("map-config")]
    [AllowAnonymous]
    public MapConfig GetMapConfig() => new(
        config["Map:TileUrl"] is { Length: > 0 } url ? url : "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
        config["Map:Attribution"] ?? "© OpenStreetMap contributors",
        MapCenter.Parse(config["Map:Center"]));
}

public record UnitsResponse(bool FeedOk, DateTime? FetchedAt, DateTime? FailingSince, List<UnitDto> Units);
public record UnitDto(int FeedId, string Title, double Lat, double Lng, short Heading, int Status, string StatusName,
    UnitVehicle? Vehicle, List<UnitDriver> Drivers, UnitRide? Ride, List<int> CategoryIds, UnitShift? Shift = null)
{
    /// <summary>The position comes from the driver app (not the NetCab feed).</summary>
    public bool FromApp { get; init; }
}
/// <summary>Running shift of the car (driver app car login); PauseStartedAt set = the driver is on pause.</summary>
public record UnitShift(long Id, int DriverId, string Driver, DateTime StartedAt, DateTime? PauseStartedAt);
public record UnitVehicle(int Id, string VehicleNumber, string Registration, string Make, string Model, string? Color);
public record UnitDriver(int Id, string Name, string? DriverNumber, string? Phone);
public record UnitRide(long Id, RideStatus Status, string PickupAddress, string? DestinationAddress, string? PassengerName);
/// <param name="Status">Feed status: &lt; 0 offline, 0 free, 1 assigning, 2 to the customer, 3 with the customer.</param>
public record RoutePoint(DateTime At, decimal Lat, decimal Lng, short Status, short Heading);
public record TrackPoint(DateTime At, decimal Lat, decimal Lng, short Heading, short Status);
public record MapConfig(string TileUrl, string Attribution, double[] Center);

/// <summary>Map:Center "lat,lng" (invariant culture); missing or invalid = Ljubljana.</summary>
public static class MapCenter
{
    public static readonly double[] Default = [46.0569, 14.5058];

    public static double[] Parse(string? text)
    {
        var parts = (text ?? "").Split(',', StringSplitOptions.TrimEntries);
        return parts.Length == 2
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lat)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lng)
            && lat is >= -90 and <= 90 && lng is >= -180 and <= 180
            ? [lat, lng] : Default;
    }
}
