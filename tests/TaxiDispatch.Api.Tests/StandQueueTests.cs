using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Tests;

/// <summary>Queue rules only (no database): arrival order, keeping the place, the grace period.</summary>
public class StandQueueTests
{
    private static readonly MapAreas.Area StandA = new(1, "A", [[46.0, 14.0], [46.0, 14.01], [46.01, 14.01], [46.01, 14.0]]);
    private static readonly MapAreas.Area StandB = new(2, "B", [[46.1, 14.0], [46.1, 14.01], [46.11, 14.01], [46.11, 14.0]]);
    private static readonly MapAreas.Area[] Stands = [StandA, StandB];
    private static readonly DateTime T0 = new(2026, 11, 18, 8, 0, 0, DateTimeKind.Utc);

    private static UnitMarker InA(int id, int status = 0) => new(id, $"C{id}", 46.005, 14.005, 0, status, 0, null);
    private static UnitMarker InB(int id) => new(id, $"C{id}", 46.105, 14.005, 0, 0, 0, null);
    private static UnitMarker Away(int id) => new(id, $"C{id}", 46.5, 14.5, 0, 0, 0, null);

    private static List<int> Order(StandQueue q, int standId) =>
        q.Current().Where(e => e.StandId == standId).Select(e => e.FeedId).ToList();

    [Fact]
    public void First_come_first_in_line_and_place_is_kept()
    {
        var q = new StandQueue(null!);
        q.Update([InA(7)], Stands, T0);
        q.Update([InA(7), InA(3)], Stands, T0.AddSeconds(5));
        q.Update([InA(3), InA(7)], Stands, T0.AddSeconds(10)); // feed order doesn't matter

        Assert.Equal([7, 3], Order(q, 1));
        Assert.Equal(T0, q.Current().First(e => e.FeedId == 7).Since);
    }

    [Fact]
    public void Only_free_cars_inside_a_stand_queue()
    {
        var q = new StandQueue(null!);
        q.Update([InA(1, status: 2), InA(2), Away(3), InB(4)], Stands, T0);

        Assert.Equal([2], Order(q, 1));
        Assert.Equal([4], Order(q, 2));
    }

    [Fact]
    public void Leaving_briefly_keeps_the_place_longer_loses_it()
    {
        var q = new StandQueue(null!);
        q.Update([InA(1)], Stands, T0);
        q.Update([InA(1), InA(2)], Stands, T0.AddSeconds(5));

        q.Update([Away(1), InA(2)], Stands, T0.AddSeconds(20));      // GPS jump: 15 s after last seen
        q.Update([InA(1), InA(2)], Stands, T0.AddSeconds(25));       // back within the grace period
        Assert.Equal([1, 2], Order(q, 1));

        q.Update([Away(1), InA(2)], Stands, T0.AddSeconds(30));
        q.Update([Away(1), InA(2)], Stands, T0.AddSeconds(30) + StandQueue.Grace + TimeSpan.FromSeconds(1));
        Assert.Equal([2], Order(q, 1));

        q.Update([InA(1), InA(2)], Stands, T0.AddSeconds(90));       // returns → back of the line
        Assert.Equal([2, 1], Order(q, 1));
    }

    [Fact]
    public void Moving_to_another_stand_starts_at_the_back_there()
    {
        var q = new StandQueue(null!);
        q.Update([InA(1), InB(2)], Stands, T0);
        q.Update([InB(1), InB(2)], Stands, T0.AddSeconds(5));

        Assert.Empty(Order(q, 1));
        Assert.Equal([2, 1], Order(q, 2));
    }

    [Fact]
    public void Zones_queue_by_arrival_and_stand_cars_count_in_their_zone()
    {
        // a zone around both stands: cars on stand A and B and one between them
        MapAreas.Area[] zones = [new(9, "Z", [[45.9, 13.9], [45.9, 14.2], [46.2, 14.2], [46.2, 13.9]])];
        var stands = new StandQueue(null!);
        var zoneQueue = new ZoneQueue(null!);
        UnitMarker between = new(5, "C5", 46.05, 14.05, 0, 0, 0, null);
        foreach (var (units, at) in new[] { (new[] { InA(1) }, T0), (new[] { InA(1), between }, T0.AddSeconds(5)),
                     (new[] { InB(2), InA(1), between }, T0.AddSeconds(10)) })
        {
            stands.Update(units, Stands, at);
            zoneQueue.Update(units, zones, at);
        }

        Assert.Equal([1, 5, 2], Order(zoneQueue, 9));
        Assert.Equal([1], Order(stands, 1));     // the stand line is unchanged
    }

    [Fact]
    public void Cars_of_a_deleted_stand_drop_out()
    {
        var q = new StandQueue(null!);
        q.Update([InA(1)], Stands, T0);
        q.Update([], [StandB], T0.AddSeconds(5));

        Assert.Empty(q.Current());
    }
}
