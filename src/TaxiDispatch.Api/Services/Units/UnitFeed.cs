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
