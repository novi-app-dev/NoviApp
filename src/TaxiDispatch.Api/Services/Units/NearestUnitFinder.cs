using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Services.Units;

/// <summary>
/// Free cars nearest to a point by driving time, and which special requests a driver / vehicle pair doesn't meet.
/// Used by a ride's nearest cars (all cars, missing requests as a warning) and by the order form (only cars that meet them).
/// </summary>
public class NearestUnitFinder(TaxiDbContext db, UnitTracker tracker, OsrmClient osrm)
{
    /// <summary>Free cars ranked first by straight line; only this many are asked from OSRM.</summary>
    private const int Candidates = 15;

    /// <summary>
    /// Free feed units with an active, unblocked vehicle and no assigned / picked-up ride, fastest by road first
    /// (straight line when OSRM is down). Driver = the vehicle's active, unblocked default driver, or null.
    /// </summary>
    /// <param name="categoryIds">Special requests: driver categories are checked on the driver, vehicle categories on the vehicle.</param>
    /// <param name="onlyMatching">true = leave out cars that miss any of them; false = list them with MissingSpecialRequests.</param>
    public async Task<List<NearestUnitDto>> FindAsync(GeoPoint pickup, IReadOnlyCollection<int> categoryIds, bool onlyMatching,
        int limit, CancellationToken ct = default)
    {
        var cars = (await FreeCarsAsync(categoryIds, ct)).Where(c => !onlyMatching || c.Missing.Count == 0);
        return await RankAsync(cars, pickup, limit, ct);
    }

    /// <summary>A free car that could take a ride: feed unit, its vehicle, the default driver (or null), missing requests.</summary>
    public record FreeCar(MatchedUnit Match, UnitDriver? Driver, GeoPoint Point, List<CategoryDto> Missing);

    /// <summary>Free feed units with an active, unblocked vehicle and no assigned / picked-up ride.</summary>
    public async Task<List<FreeCar>> FreeCarsAsync(IReadOnlyCollection<int> categoryIds, CancellationToken ct = default)
    {
        var free = tracker.Current.Units.Where(u => UnitStatuses.FromFeed(u.Status) == UnitStatus.Free).ToList();
        var cars = (await UnitMatcher.MatchAsync(db, free, ct))
            .Where(m => m is { Vehicle: not null, VehicleBlocked: false, Ride: null })
            .Select(m => (Match: m, Driver: m.Drivers.FirstOrDefault(d => !d.Blocked)?.Driver, Point: new GeoPoint(m.Unit.Lat, m.Unit.Lng)))
            .ToList();
        var missing = await MissingAsync(categoryIds, cars.Select(c => (c.Driver?.Id, (int?)c.Match.Vehicle!.Id)).ToList(), ct);
        return cars.Select(c => new FreeCar(c.Match, c.Driver, c.Point, missing[(c.Driver?.Id, c.Match.Vehicle!.Id)])).ToList();
    }

    /// <summary>
    /// The given cars fastest by road to the pickup first (the nearest few by straight line are asked from OSRM; cars it
    /// can't route, or all when it is down, follow by straight line).
    /// </summary>
    public async Task<List<NearestUnitDto>> RankAsync(IEnumerable<FreeCar> cars, GeoPoint pickup, int limit, CancellationToken ct = default)
    {
        var candidates = cars.OrderBy(c => c.Point.DistanceKm(pickup)).Take(Candidates).ToList();
        if (candidates.Count == 0) return [];
        var legs = await osrm.TableAsync(candidates.Select(c => c.Point).ToList(), pickup, ct);
        return candidates
            .Select((c, i) => (c, Leg: legs?[i], Km: legs?[i]?.DistanceKm ?? Math.Round((decimal)c.Point.DistanceKm(pickup), 2)))
            .OrderBy(x => x.Leg is null).ThenBy(x => x.Leg?.DurationMin).ThenBy(x => x.Km)
            .Take(limit)
            .Select(x => ToDto(x.c, x.Km, x.Leg?.DurationMin, x.Leg is not null))
            .ToList();
    }

    public static NearestUnitDto ToDto(FreeCar c, decimal km, int? etaMin, bool byRoad) => new(
        c.Match.Unit.FeedId, c.Match.Unit.Title, c.Match.Unit.Lat, c.Match.Unit.Lng, c.Match.Unit.Heading,
        c.Match.Vehicle!, c.Driver, km, etaMin, byRoad, c.Missing);

    /// <summary>
    /// Requested categories each driver / vehicle pair doesn't meet: driver categories the driver lacks, vehicle categories
    /// the vehicle lacks (no driver / no vehicle = missing). One entry per distinct pair.
    /// </summary>
    public async Task<Dictionary<(int? DriverId, int? VehicleId), List<CategoryDto>>> MissingAsync(
        IReadOnlyCollection<int> categoryIds, IReadOnlyCollection<(int? DriverId, int? VehicleId)> pairs, CancellationToken ct = default)
    {
        var result = pairs.Distinct().ToDictionary(p => p, _ => new List<CategoryDto>());
        if (categoryIds.Count == 0 || result.Count == 0) return result;
        var wanted = await db.Categories.Where(c => categoryIds.Contains(c.Id))
            .OrderBy(c => c.TypeId).ThenBy(c => c.Name).Select(CategoryDto.Projection).ToListAsync(ct);
        if (wanted.Count == 0) return result;

        var ids = wanted.Select(c => c.Id).ToList();
        var driverIds = result.Keys.Select(p => p.DriverId).OfType<int>().Distinct().ToList();
        var vehicleIds = result.Keys.Select(p => p.VehicleId).OfType<int>().Distinct().ToList();
        var driverHas = (await db.DriverCategories
                .Where(dc => driverIds.Contains(dc.DriverId) && ids.Contains(dc.CategoryId))
                .Select(dc => new { dc.DriverId, dc.CategoryId }).ToListAsync(ct))
            .Select(x => (x.DriverId, x.CategoryId)).ToHashSet();
        var vehicleHas = (await db.VehicleCategories
                .Where(vc => vehicleIds.Contains(vc.VehicleId) && ids.Contains(vc.CategoryId))
                .Select(vc => new { vc.VehicleId, vc.CategoryId }).ToListAsync(ct))
            .Select(x => (x.VehicleId, x.CategoryId)).ToHashSet();

        foreach (var pair in result.Keys)
            result[pair] = wanted.Where(c => c.TypeId == CategoryType.Driver
                ? !(pair.DriverId is int d && driverHas.Contains((d, c.Id)))
                : !(pair.VehicleId is int v && vehicleHas.Contains((v, c.Id)))).ToList();
        return result;
    }
}
