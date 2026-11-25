using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Units;

/// <summary>A feed unit with its active vehicle (feed title = vehicle_number), current ride and driver(s).</summary>
/// <param name="Drivers">The driver logged in to the car (running shift), else the ride's driver while on a ride, else the active
/// drivers whose default vehicle it is (a guess).</param>
public record MatchedUnit(UnitMarker Unit, UnitVehicle? Vehicle, bool VehicleBlocked, List<MatchedDriver> Drivers, UnitRide? Ride);

public record MatchedDriver(UnitDriver Driver, bool Blocked);

/// <summary>Matches feed units to vehicles, drivers and rides live (no cache). Used by the map and by nearest free cars.</summary>
public static class UnitMatcher
{
    /// <summary>Rides that keep a car busy.</summary>
    public static readonly RideStatus[] DrivingStatuses = [RideStatus.Assigning, RideStatus.Assigned, RideStatus.PickedUp];

    public static async Task<List<MatchedUnit>> MatchAsync(TaxiDbContext db, IReadOnlyList<UnitMarker> units, CancellationToken ct)
    {
        var titles = units.Select(u => u.Title).Distinct().ToList();

        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(v => v.Active && v.VehicleNumber != null && titles.Contains(v.VehicleNumber))
            .Select(v => new { Dto = new UnitVehicle(v.Id, v.VehicleNumber!, v.Registration, v.Make, v.Model, v.Color), v.Blocked })
            .ToListAsync(ct);
        var vehicleIds = vehicles.Select(v => v.Dto.Id).ToList();

        var rides = await db.Rides.AsNoTracking()
            .Where(r => r.VehicleId != null && vehicleIds.Contains(r.VehicleId.Value) && DrivingStatuses.Contains(r.Status))
            .OrderByDescending(r => r.AssignedAt)
            .Select(r => new
            {
                VehicleId = r.VehicleId!.Value,
                Ride = new UnitRide(r.Id, r.Status, r.PickupAddress, r.DestinationAddress, r.PassengerName),
                Driver = r.Driver == null ? null : new MatchedDriver(
                    new UnitDriver(r.Driver.Id, r.Driver.Name + " " + r.Driver.Surname, r.Driver.DriverNumber, r.Driver.Phone),
                    r.Driver.Blocked)
            })
            .ToListAsync(ct);
        var rideByVehicle = rides.GroupBy(r => r.VehicleId).ToDictionary(g => g.Key, g => g.First());

        var defaultDrivers = (await db.Drivers.AsNoTracking()
                .Where(d => d.Active && d.DefaultVehicleId != null && vehicleIds.Contains(d.DefaultVehicleId.Value))
                .OrderBy(d => d.Surname).ThenBy(d => d.Name)
                .Select(d => new
                {
                    VehicleId = d.DefaultVehicleId!.Value,
                    Driver = new MatchedDriver(new UnitDriver(d.Id, d.Name + " " + d.Surname, d.DriverNumber, d.Phone), d.Blocked)
                })
                .ToListAsync(ct))
            .ToLookup(d => d.VehicleId, d => d.Driver);

        // driver logged in to the car with the driver app (running shift) = the real driver, no guessing
        var shiftDrivers = await db.DriverShifts.AsNoTracking()
            .Where(s => s.EndedAt == null && vehicleIds.Contains(s.VehicleId))
            .Select(s => new
            {
                s.VehicleId,
                Driver = new MatchedDriver(
                    new UnitDriver(s.Driver.Id, s.Driver.Name + " " + s.Driver.Surname, s.Driver.DriverNumber, s.Driver.Phone),
                    s.Driver.Blocked)
            })
            .ToDictionaryAsync(s => s.VehicleId, s => s.Driver, ct);

        var vehicleByNumber = vehicles.ToDictionary(v => v.Dto.VehicleNumber);
        return units.Select(u =>
        {
            var vehicle = vehicleByNumber.GetValueOrDefault(u.Title);
            var ride = vehicle is null ? null : rideByVehicle.GetValueOrDefault(vehicle.Dto.Id);
            // logged-in driver first, then the driver of the car's ride, then the car's default drivers (a guess)
            List<MatchedDriver> drivers = vehicle is not null && shiftDrivers.TryGetValue(vehicle.Dto.Id, out var logged) ? [logged]
                : ride?.Driver is { } d ? [d]
                : vehicle is null ? [] : defaultDrivers[vehicle.Dto.Id].ToList();
            return new MatchedUnit(u, vehicle?.Dto, vehicle?.Blocked ?? false, drivers, ride?.Ride);
        }).ToList();
    }
}
