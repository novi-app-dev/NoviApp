using System.Globalization;
using System.Xml.Linq;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Services.Units;

/// <summary>Car status as sent by the fleet system's position feed.</summary>
public enum UnitStatus { Offline, Free, Assigning, ToCustomer, WithCustomer, Unknown }

public static class UnitStatuses
{
    /// <summary>Feed values: &lt; 0 offline, 0 free, 1 assigning, 2 on the way to the customer, 3 with the customer.</summary>
    public static UnitStatus FromFeed(int status) => status switch
    {
        < 0 => UnitStatus.Offline,
        0 => UnitStatus.Free,
        1 => UnitStatus.Assigning,
        2 => UnitStatus.ToCustomer,
        3 => UnitStatus.WithCustomer,
        _ => UnitStatus.Unknown
    };

    /// <summary>"offline", "free", "assigning", "to_customer", "with_customer", "unknown".</summary>
    public static string Name(int status) => SnakeCaseEnumConverter<UnitStatus>.ToDb(FromFeed(status));
}

/// <summary>One car from the feed. Title is the car number (= vehicles.vehicle_number).</summary>
public record UnitMarker(int FeedId, string Title, double Lat, double Lng, short Heading, int Status, int Type, string? Imsi);

/// <summary>
/// Reads the fleet system's position feed (Units:FeedUrl, XML ArrayOfMapMarker). Empty URL = off.
/// Errors are logged and return null, so the last known positions stay on the map.
/// </summary>
public class UnitFeedClient(HttpClient http, ILogger<UnitFeedClient> log)
{
    public bool Enabled => http.BaseAddress is not null;

    public async Task<List<UnitMarker>?> GetAsync(CancellationToken ct = default)
    {
        if (!Enabled) return null;
        try
        {
            await using var stream = await http.GetStreamAsync((Uri?)null, ct);
            var doc = await XDocument.LoadAsync(stream, LoadOptions.None, ct);
            return doc.Root?.Elements().Where(e => e.Name.LocalName == "MapMarker")
                .Select(Parse).OfType<UnitMarker>().ToList() ?? [];
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Unit position feed failed");
            return null;
        }
    }

    private static UnitMarker? Parse(XElement e)
    {
        string? Get(string name) => e.Elements().FirstOrDefault(x => x.Name.LocalName == name)?.Value.Trim();
        static double? Num(string? s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

        if (!int.TryParse(Get("Id"), out var id) || Num(Get("Lat")) is not { } lat || Num(Get("Lon")) is not { } lng) return null;
        if (lat is 0 or < -90 or > 90 || lng is 0 or < -180 or > 180) return null; // no fix
        var title = Get("Title");
        return new UnitMarker(id, string.IsNullOrEmpty(title) ? id.ToString(CultureInfo.InvariantCulture) : title,
            lat, lng, (short)((int)(Num(Get("Heading")) ?? 0) % 360), (int)(Num(Get("Status")) ?? 0),
            (int)(Num(Get("Type")) ?? 0), string.IsNullOrEmpty(Get("Imsi")) ? null : Get("Imsi"));
    }
}

/// <summary>
/// Development only (Units:DemoUnits = count, 0 = off): simulated cars added to the real feed so every status can be seen
/// on the map. Titles "D1", "D2", …, feed ids from 900001, statuses cycling 0 (free), 0, 1, 2, 3, 0, -1 (offline); each drives a circle
/// of about 1 km around a point in Ljubljana, one lap in 10 minutes.
/// </summary>
public static class DemoUnits
{
    private static readonly int[] Statuses = [0, 0, 1, 2, 3, 0, -1];

    public static IEnumerable<UnitMarker> Generate(int count, DateTime now)
    {
        const double lapSeconds = 600, radiusKm = 1.0;
        for (var i = 0; i < Math.Min(count, 100); i++)
        {
            // centres spread on a ring around the city centre
            var ring = 2 * Math.PI * i / Math.Max(count, 1);
            var cLat = 46.0569 + 0.03 * Math.Sin(ring);
            var cLng = 14.5058 + 0.045 * Math.Cos(ring);
            var angle = 2 * Math.PI * ((now.TimeOfDay.TotalSeconds / lapSeconds) + i / 7.0);
            var lat = cLat + radiusKm / 111.0 * Math.Cos(angle);
            var lng = cLng + radiusKm / (111.0 * Math.Cos(cLat * Math.PI / 180)) * Math.Sin(angle);
            var heading = (short)(((angle * 180 / Math.PI) + 90) % 360); // tangent, clockwise
            yield return new UnitMarker(900001 + i, $"D{i + 1}", lat, lng, heading, Statuses[i % Statuses.Length], 0, null);
        }
    }
}

/// <summary>Latest feed snapshot, shared by the polling service (writer) and UnitsController (reader).</summary>
public class UnitTracker
{
    public record Snapshot(IReadOnlyList<UnitMarker> Units, DateTime? FetchedAt, bool FeedOk, DateTime? FailingSince);

    private volatile Snapshot _current = new([], null, false, null);

    public Snapshot Current => _current;

    public void Update(IReadOnlyList<UnitMarker> units) => _current = new(units, DateTime.UtcNow, true, null);

    /// <summary>Keeps the last positions, marks the feed as down.</summary>
    public void Fail()
    {
        var s = _current;
        _current = s with { FeedOk = false, FailingSince = s.FailingSince ?? DateTime.UtcNow };
    }
}
