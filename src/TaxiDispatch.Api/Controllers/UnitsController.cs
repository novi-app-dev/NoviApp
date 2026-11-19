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
    /// <c>feedOk = false</c>: the feed is down, positions are the last known ones.
    /// </summary>
    [HttpGet]
    public async Task<UnitsResponse> GetAll(CancellationToken ct)
    {
        var snap = tracker.Current;
        var units = (await UnitMatcher.MatchAsync(Db, snap.Units, ct))
            .Select(m => new UnitDto(m.Unit.FeedId, m.Unit.Title, m.Unit.Lat, m.Unit.Lng, m.Unit.Heading, m.Unit.Status,
                UnitStatuses.Name(m.Unit.Status), m.Vehicle, m.Drivers.Select(d => d.Driver).ToList(), m.Ride))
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

    /// <summary>Map tiles for the map page (Map:TileUrl, Map:Attribution).</summary>
    [HttpGet("map-config")]
    [AllowAnonymous]
    public MapConfig GetMapConfig() => new(
        config["Map:TileUrl"] is { Length: > 0 } url ? url : "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
        config["Map:Attribution"] ?? "© OpenStreetMap contributors");
}

public record UnitsResponse(bool FeedOk, DateTime? FetchedAt, DateTime? FailingSince, List<UnitDto> Units);
public record UnitDto(int FeedId, string Title, double Lat, double Lng, short Heading, int Status, string StatusName,
    UnitVehicle? Vehicle, List<UnitDriver> Drivers, UnitRide? Ride);
public record UnitVehicle(int Id, string VehicleNumber, string Registration, string Make, string Model, string? Color);
public record UnitDriver(int Id, string Name, string? DriverNumber, string? Phone);
public record UnitRide(long Id, RideStatus Status, string PickupAddress, string? DestinationAddress, string? PassengerName);
public record TrackPoint(DateTime At, decimal Lat, decimal Lng, short Heading, short Status);
public record MapConfig(string TileUrl, string Attribution);
