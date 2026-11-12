using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Live car positions (fleet feed, refreshed every few seconds) and their saved track, for the map.</summary>
public class UnitsController(TaxiDbContext db, UnitTracker tracker, IConfiguration config) : ApiControllerBase(db)
{
    private static readonly RideStatus[] DrivingStatuses = [RideStatus.Assigned, RideStatus.PickedUp];

    /// <summary>
    /// All cars from the feed with the matched vehicle (vehicle_number = feed title), its driver(s) and current ride.
    /// <c>feedOk = false</c>: the feed is down, positions are the last known ones.
    /// </summary>
    [HttpGet]
    public async Task<UnitsResponse> GetAll(CancellationToken ct)
    {
        var snap = tracker.Current;
        var titles = snap.Units.Select(u => u.Title).Distinct().ToList();

        var vehicles = await Db.Vehicles.AsNoTracking()
            .Where(v => v.Active && v.VehicleNumber != null && titles.Contains(v.VehicleNumber))
            .Select(v => new UnitVehicle(v.Id, v.VehicleNumber!, v.Registration, v.Make, v.Model, v.Color))
            .ToListAsync(ct);
        var vehicleIds = vehicles.Select(v => v.Id).ToList();

        var rides = await Db.Rides.AsNoTracking()
            .Where(r => r.VehicleId != null && vehicleIds.Contains(r.VehicleId.Value) && DrivingStatuses.Contains(r.Status))
            .OrderByDescending(r => r.AssignedAt)
            .Select(r => new
            {
                VehicleId = r.VehicleId!.Value,
                Ride = new UnitRide(r.Id, r.Status, r.PickupAddress, r.DestinationAddress, r.PassengerName),
                Driver = r.Driver == null ? null : new UnitDriver(r.Driver.Id, r.Driver.Name + " " + r.Driver.Surname, r.Driver.DriverNumber, r.Driver.Phone)
            })
            .ToListAsync(ct);
        var rideByVehicle = rides.GroupBy(r => r.VehicleId).ToDictionary(g => g.Key, g => g.First());

        var defaultDrivers = (await Db.Drivers.AsNoTracking()
                .Where(d => d.Active && d.DefaultVehicleId != null && vehicleIds.Contains(d.DefaultVehicleId.Value))
                .OrderBy(d => d.Surname).ThenBy(d => d.Name)
                .Select(d => new { VehicleId = d.DefaultVehicleId!.Value, Driver = new UnitDriver(d.Id, d.Name + " " + d.Surname, d.DriverNumber, d.Phone) })
                .ToListAsync(ct))
            .ToLookup(d => d.VehicleId, d => d.Driver);

        var vehicleByNumber = vehicles.ToDictionary(v => v.VehicleNumber);
        var units = snap.Units.Select(u =>
        {
            var vehicle = vehicleByNumber.GetValueOrDefault(u.Title);
            var ride = vehicle is null ? null : rideByVehicle.GetValueOrDefault(vehicle.Id);
            List<UnitDriver> drivers = ride?.Driver is { } d ? [d]
                : vehicle is null ? [] : defaultDrivers[vehicle.Id].ToList();
            return new UnitDto(u.FeedId, u.Title, u.Lat, u.Lng, u.Heading, u.Status, UnitStatuses.Name(u.Status),
                vehicle, drivers, ride?.Ride);
        }).OrderBy(u => u.Title.Length).ThenBy(u => u.Title).ToList();

        return new UnitsResponse(snap.FeedOk, snap.FetchedAt, snap.FailingSince, units);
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
