using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Units;

/// <summary>
/// Cars reporting from the driver app (heartbeat → unit_states) as feed units, so the map, nearest cars, car
/// suggestion, stand queues, the car track and the customer's tracking page work for them without the NetCab feed.
/// Only cars with a running shift and a position from the last <see cref="Fresh"/>. The app's position wins over the
/// feed for the same car (title = vehicle_number). Status like the feed: paused = -1 (offline), free 0, offered 1,
/// to the customer 2, with the customer 3.
/// </summary>
public static class AppUnits
{
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(60);

    /// <summary>Feed ids of app cars: this + vehicle id (the NetCab ids are far smaller).</summary>
    public const int FeedIdBase = 1_000_000_000;

    public static bool IsAppUnit(UnitMarker u) => u.FeedId >= FeedIdBase;

    public static async Task<List<UnitMarker>> LoadAsync(TaxiDbContext db, DateTime now, CancellationToken ct = default)
    {
        var since = now - Fresh;
        var cars = await db.UnitStates.AsNoTracking()
            .Where(s => s.Position && s.PositionAt >= since && s.Lat != null && s.Lng != null
                        && s.Shift != null && s.Shift.EndedAt == null && s.Vehicle.VehicleNumber != null)
            .Select(s => new
            {
                s.VehicleId, Title = s.Vehicle.VehicleNumber!, Lat = (double)s.Lat!, Lng = (double)s.Lng!, s.Heading,
                Paused = s.Shift!.PauseStartedAt != null,
            })
            .ToListAsync(ct);
        if (cars.Count == 0) return [];
        var ids = cars.Select(c => c.VehicleId).ToList();
        var open = new[] { RideStatus.Assigning, RideStatus.Assigned, RideStatus.PickedUp };
        var rides = await db.Rides.AsNoTracking()
            .Where(r => r.VehicleId != null && ids.Contains(r.VehicleId.Value) && open.Contains(r.Status))
            .Select(r => new { VehicleId = r.VehicleId!.Value, r.Status })
            .ToListAsync(ct);
        return cars.Select(c =>
        {
            var statuses = rides.Where(r => r.VehicleId == c.VehicleId).Select(r => r.Status).ToList();
            var status = c.Paused ? -1
                : statuses.Contains(RideStatus.PickedUp) ? 3
                : statuses.Contains(RideStatus.Assigned) ? 2
                : statuses.Contains(RideStatus.Assigning) ? 1 : 0;
            return new UnitMarker(FeedIdBase + c.VehicleId, c.Title, c.Lat, c.Lng, c.Heading ?? 0, status, 0, null);
        }).ToList();
    }

    /// <summary>Feed units with the app cars on top (an app car replaces the feed unit with its title).</summary>
    public static List<UnitMarker> Merge(IEnumerable<UnitMarker> feed, IReadOnlyCollection<UnitMarker> app)
    {
        var titles = app.Select(a => a.Title).ToHashSet();
        return [.. feed.Where(u => !titles.Contains(u.Title)), .. app];
    }
}
