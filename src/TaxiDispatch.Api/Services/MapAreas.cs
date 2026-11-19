using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Zones and stands kept in memory (a few dozen polygons), so locating a pickup or a car costs no database read.
/// Loaded on first use; <see cref="Invalidate"/> after every zone / stand write reloads them on the next use.
/// </summary>
public class MapAreas(IServiceScopeFactory scopes)
{
    public record Area(int Id, string Title, double[][] Polygon);
    /// <summary>Dispatch rules of a zone: limits (null = none) and backup zones in order.</summary>
    public record ZoneRules(int? DistanceLimitM, int? MaxPickupMinutes, IReadOnlyList<int> BackupZoneIds);

    public record Snapshot(IReadOnlyList<Area> Zones, IReadOnlyList<Area> StandLocations, IReadOnlyList<Area> StandAddresses,
        IReadOnlyDictionary<int, ZoneRules> Rules, IReadOnlyDictionary<int, int?> BackupStand)
    {
        public Area? Zone(int id) => Zones.FirstOrDefault(z => z.Id == id);
        public Area? StandLocation(int id) => StandLocations.FirstOrDefault(x => x.Id == id);
    }

    private volatile Snapshot? _current;
    private readonly SemaphoreSlim _loading = new(1, 1);

    public void Invalidate() => _current = null;

    public async Task<Snapshot> GetAsync(CancellationToken ct = default)
    {
        if (_current is { } s) return s;
        await _loading.WaitAsync(ct);
        try
        {
            if (_current is { } again) return again;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
            var zones = await db.Zones.AsNoTracking().OrderBy(z => z.OrderValue).ThenBy(z => z.Id)
                .Select(z => new
                {
                    z.Id, z.Title, z.Polygon, z.AutodispatchDistanceLimit, z.DriverPickupMaximumMinutes,
                    z.BackupZone1Id, z.BackupZone2Id, z.BackupZone3Id, z.BackupZone4Id, z.BackupZone5Id,
                }).ToListAsync(ct);
            var stands = await db.Stands.AsNoTracking().OrderBy(x => x.OrderValue).ThenBy(x => x.Id)
                .Select(x => new { x.Id, x.Title, x.LocationPolygon, x.AddressPolygon, x.BackupStandId }).ToListAsync(ct);
            var snap = new Snapshot(
                zones.Select(z => new Area(z.Id, z.Title, z.Polygon)).ToList(),
                stands.Select(x => new Area(x.Id, x.Title, x.LocationPolygon)).ToList(),
                stands.Select(x => new Area(x.Id, x.Title, x.AddressPolygon)).ToList(),
                zones.ToDictionary(z => z.Id, z => new ZoneRules(z.AutodispatchDistanceLimit, z.DriverPickupMaximumMinutes,
                    new[] { z.BackupZone1Id, z.BackupZone2Id, z.BackupZone3Id, z.BackupZone4Id, z.BackupZone5Id }
                        .OfType<int>().ToList())),
                stands.ToDictionary(x => x.Id, x => x.BackupStandId));
            _current = snap;
            return snap;
        }
        finally { _loading.Release(); }
    }

    /// <summary>Zone and stand (by the stand's address polygon) a pickup belongs to; first in list order wins.</summary>
    public async Task<(Area? Zone, Area? Stand)> LocateAsync(double lat, double lon, CancellationToken ct = default)
    {
        var s = await GetAsync(ct);
        return (First(s.Zones, lat, lon), First(s.StandAddresses, lat, lon));
    }

    public static Area? First(IReadOnlyList<Area> areas, double lat, double lon) =>
        areas.FirstOrDefault(a => Polygons.Contains(a.Polygon, lat, lon));
}
