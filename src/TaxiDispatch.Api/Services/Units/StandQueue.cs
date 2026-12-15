namespace TaxiDispatch.Api.Services.Units;

/// <summary>
/// Taxi stand queues: a free car (feed status 0) inside a stand's location polygon is registered to that stand, first in
/// first out by the time it arrived. A car that leaves the polygon or stops being free keeps its place for
/// <see cref="Grace"/> (GPS jitter, a status flicker), then drops out. Kept in memory: after an API restart the cars
/// re-join in feed order. Updated by <see cref="UnitPollingService"/> after every feed poll.
/// </summary>
public class StandQueue(MapAreas areas)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    /// <param name="StandId">The area's id (a stand here, a zone in <see cref="ZoneQueue"/>).</param>
    /// <param name="Since">When the car arrived at the stand (its place in the queue).</param>
    /// <param name="LastSeen">Last poll it was free and inside the stand.</param>
    public record Entry(int StandId, int FeedId, DateTime Since, DateTime LastSeen);

    private readonly Lock _lock = new();
    private Dictionary<int, Entry> _entries = [];

    public async Task UpdateAsync(IReadOnlyList<UnitMarker> units, DateTime now, CancellationToken ct = default)
    {
        var snap = await areas.GetAsync(ct);
        Update(units, Areas(snap), now);
    }

    /// <summary>The polygons this queue registers cars in.</summary>
    protected virtual IReadOnlyList<MapAreas.Area> Areas(MapAreas.Snapshot snap) => snap.StandLocations;

    public void Update(IReadOnlyList<UnitMarker> units, IReadOnlyList<MapAreas.Area> stands, DateTime now)
    {
        lock (_lock)
        {
            var next = new Dictionary<int, Entry>();
            foreach (var u in units)
            {
                if (UnitStatuses.FromFeed(u.Status) != UnitStatus.Free) continue;
                if (MapAreas.First(stands, u.Lat, u.Lng) is not { } stand) continue;
                next[u.FeedId] = _entries.TryGetValue(u.FeedId, out var e) && e.StandId == stand.Id
                    ? e with { LastSeen = now }
                    : new Entry(stand.Id, u.FeedId, now, now);
            }
            // not seen inside this time: keep the place during the grace period (unless the stand is gone)
            var standIds = stands.Select(s => s.Id).ToHashSet();
            foreach (var (feedId, e) in _entries)
                if (!next.ContainsKey(feedId) && now - e.LastSeen <= Grace && standIds.Contains(e.StandId))
                    next[feedId] = e;
            _entries = next;
        }
    }

    /// <summary>All queued cars, per stand in queue order.</summary>
    public IReadOnlyList<Entry> Current()
    {
        lock (_lock) return _entries.Values.OrderBy(e => e.StandId).ThenBy(e => e.Since).ThenBy(e => e.FeedId).ToList();
    }
}

/// <summary>
/// Zone queues for the driver app (user's choice: same rules as the stands, arrival order, 30 s grace): a free car
/// inside a zone polygon (first zone in list order when they overlap). Cars on a stand are in their zone's line too.
/// </summary>
public class ZoneQueue(MapAreas areas) : StandQueue(areas)
{
    protected override IReadOnlyList<MapAreas.Area> Areas(MapAreas.Snapshot snap) => snap.Zones;
}
