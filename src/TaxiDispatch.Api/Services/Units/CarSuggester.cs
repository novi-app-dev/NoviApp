using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Services.Units;

/// <summary>Where the suggested car came from (the old system's dispatch order).</summary>
public enum SuggestionSource { Stand, BackupStand, Zone, BackupZone, Nearest, None }

/// <param name="Car">The car to assign; null = no free car with a driver that meets the requests.</param>
/// <param name="Area">Stand or zone title the car was found in (null for Nearest / None).</param>
/// <param name="QueuePosition">For a stand: the car's place in the queue (1 = first; cars before it didn't qualify).</param>
public record CarSuggestion(NearestUnitDto? Car, SuggestionSource Source, string? Area, int? QueuePosition);

/// <summary>
/// The car the dispatcher should send, in this order:
/// 1. the first car in the queue of the pickup's stand, 2. the queue of that stand's backup stand(s),
/// 3. the fastest car inside the pickup's zone, 4. inside its backup zones 1–5 in order — zone steps only take cars
/// within the pickup zone's limits (distance to the pickup ≤ autodispatch distance, minutes ≤ driver pickup maximum;
/// the minutes check needs routing), 5. the nearest car anywhere.
/// Only free cars with an unblocked vehicle, a driver, no ride and all the requested special requests count.
/// </summary>
public class CarSuggester(NearestUnitFinder finder, StandQueue queue, MapAreas areas)
{
    /// <param name="standId">Stand of the pickup (null = none).</param>
    /// <param name="zoneId">Zone of the pickup (null = none).</param>
    public async Task<CarSuggestion> SuggestAsync(GeoPoint pickup, int? standId, int? zoneId, IReadOnlyCollection<int> categoryIds,
        CancellationToken ct = default)
    {
        var snap = await areas.GetAsync(ct);
        var cars = (await finder.FreeCarsAsync(categoryIds, ct)).Where(c => c.Driver is not null && c.Missing.Count == 0).ToList();
        if (cars.Count == 0) return new(null, SuggestionSource.None, null, null);
        var byFeed = cars.GroupBy(c => c.Match.Unit.FeedId).ToDictionary(g => g.Key, g => g.First());

        // 1–2: stand queues (the stand, then its backup chain; a loop in the chain stops)
        var entries = queue.Current();
        var tried = new HashSet<int>();
        var backup = false;
        for (var sid = standId; sid is int s && tried.Add(s); sid = snap.BackupStand.GetValueOrDefault(s), backup = true)
        {
            var line = entries.Where(e => e.StandId == s).ToList();
            for (var i = 0; i < line.Count; i++)
            {
                if (!byFeed.TryGetValue(line[i].FeedId, out var car)) continue;
                var dto = (await finder.RankAsync([car], pickup, 1, ct))[0];
                return new(dto, backup ? SuggestionSource.BackupStand : SuggestionSource.Stand,
                    snap.StandLocation(s)?.Title, i + 1);
            }
        }

        // 3–4: the pickup's zone, then its backup zones, within the pickup zone's limits
        if (zoneId is int z && snap.Rules.TryGetValue(z, out var rules))
        {
            var order = new List<int> { z };
            order.AddRange(rules.BackupZoneIds.Where(id => id != z).Distinct());
            for (var i = 0; i < order.Count; i++)
            {
                if (snap.Zone(order[i]) is not { } area) continue;
                var inZone = cars.Where(c => Polygons.Contains(area.Polygon, c.Point.Lat, c.Point.Lng)).ToList();
                if (inZone.Count == 0) continue;
                var ok = (await finder.RankAsync(inZone, pickup, 15, ct)).FirstOrDefault(d => Within(d, rules));
                if (ok is not null) return new(ok, i == 0 ? SuggestionSource.Zone : SuggestionSource.BackupZone, area.Title, null);
            }
        }

        // 5: nearest anywhere
        var nearest = (await finder.RankAsync(cars, pickup, 1, ct)).FirstOrDefault();
        return nearest is null ? new(null, SuggestionSource.None, null, null) : new(nearest, SuggestionSource.Nearest, null, null);
    }

    private static bool Within(NearestUnitDto car, MapAreas.ZoneRules rules) =>
        (rules.DistanceLimitM is not int m || car.DistanceKm * 1000 <= m)
        && (rules.MaxPickupMinutes is not int max || car.EtaMin is not int eta || eta <= max);
}
