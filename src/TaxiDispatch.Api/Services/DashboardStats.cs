using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;

namespace TaxiDispatch.Api.Services;

/// <summary>Dashboard numbers for a period: live rides (main DB) + archived rides (taxi_history) + car track.</summary>
public record DashboardResponse(
    DateOnly From, DateOnly To, string Currency,
    int SuccessfulRides, decimal TotalEarnings, decimal DriverEarnings, decimal CompanyEarnings,
    decimal PreviousTotalEarnings, decimal? EarningsChangePercent,
    List<string> PaymentTypes, List<string> Sources, List<string> Categories,
    List<DashboardDay> Days, List<DashboardHour> PeakHours, List<DashboardRadius> PickupRadius,
    DateOnly HoursAvailableFrom);

/// <param name="Earnings">Final prices of completed rides by payment type name.</param>
/// <param name="Channels">Finished rides by booking channel (source).</param>
/// <param name="Categories">Finished rides by special request ("No special request" for none).</param>
/// <param name="HoursActive">Cars online (status ≥ 0) in hours, from the saved track.</param>
public record DashboardDay(DateOnly Date, int Successful, int Cancelled, int Unhandled, int NoCustomer,
    Dictionary<string, decimal> Earnings, Dictionary<string, int> Channels, Dictionary<string, int> Categories,
    decimal HoursActive);

/// <param name="Cancelled">Cancelled + unhandled rides that were due in this hour.</param>
public record DashboardHour(int Hour, int Successful, int Cancelled);

/// <summary>Assigned rides by the car's straight-line distance to the pickup at assignment.</summary>
public record DashboardRadius(int Bucket, string Label, string Source, int All, int Successful);

/// <summary>
/// Outcomes: completed = successful; cancelled with no driver = unhandled; other cancelled = cancelled;
/// no_show = no customer. Open rides are not counted. Days are local days (Stats:TimeZone, default Europe/Ljubljana),
/// a ride counts on the day it was due (pickup time, else order time).
/// </summary>
public class DashboardStats(TaxiDbContext db, HistoryDbContext history, IConfiguration config)
{
    public const string NoSpecialRequest = "No special request";
    public const string NotSet = "Not set";
    public static readonly string[] RadiusLabels =
        ["0–500 m", "500–1000 m", "1–1.5 km", "1.5–2 km", "2–3 km", "3–4 km", "4–5 km", "5 km +"];

    private string TimeZone => config["Stats:TimeZone"] is { Length: > 0 } tz ? tz : "Europe/Ljubljana";

    public static string SourceLabel(string source) => source switch
    {
        "phone" => "Call center", "app" => "User app", "web" => "Web", "street" => "Street pickup",
        "telegram" => "Telegram", "whatsapp" => "WhatsApp", "viber" => "Viber", "signal" => "Signal", _ => source,
    };

    public async Task<DashboardResponse> GetAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (start, end) = (ToUtc(from), ToUtc(to.AddDays(1)));
        var days = new SortedDictionary<DateOnly, DayAcc>();
        for (var d = from; d <= to; d = d.AddDays(1)) days[d] = new DayAcc();
        var hours = Enumerable.Range(0, 24).Select(_ => new int[2]).ToArray();
        var radius = new Dictionary<(int Bucket, string Source), int[]>();
        decimal company = 0;

        // ---- ride aggregates from both databases (one GROUPING SETS query each) ----
        foreach (var (conn, sql) in new[] { (Conn(db), MainRidesSql), (Conn(history), HistoryRidesSql) })
        {
            await foreach (var r in QueryAsync(conn, sql, start, end, ct))
            {
                var g = r.GetInt32(0);
                DateOnly? day = r.IsDBNull(1) ? null : DateOnly.FromDateTime(r.GetDateTime(1));
                var outcome = r.IsDBNull(3) ? null : r.GetString(3);
                var source = r.IsDBNull(4) ? null : SourceLabel(r.GetString(4));
                var n = (int)r.GetInt64(7);
                switch (g)
                {
                    case GDayOutcome when day is { } d && days.TryGetValue(d, out var acc):
                        acc.Add(outcome!, n);
                        break;
                    case GDayPayment when day is { } d && days.TryGetValue(d, out var acc):
                        var price = r.GetDecimal(8);
                        if (price != 0) acc.Earnings[r.GetString(5)] = acc.Earnings.GetValueOrDefault(r.GetString(5)) + price;
                        company += r.GetDecimal(9);
                        break;
                    case GDaySource when day is { } d && days.TryGetValue(d, out var acc):
                        acc.Channels[source!] = acc.Channels.GetValueOrDefault(source!) + n;
                        break;
                    case GHourOutcome:
                        var h = r.GetInt32(2);
                        if (outcome == "successful") hours[h][0] += n;
                        else if (outcome is "cancelled" or "unhandled") hours[h][1] += n;
                        break;
                    case GBucketSourceOutcome when !r.IsDBNull(6):
                        var key = (r.GetInt32(6), source!);
                        if (!radius.TryGetValue(key, out var v)) radius[key] = v = new int[2];
                        v[0] += n;
                        if (outcome == "successful") v[1] += n;
                        break;
                }
            }
        }

        // ---- special requests per day ----
        foreach (var (conn, sql) in new[] { (Conn(db), MainCategoriesSql), (Conn(history), HistoryCategoriesSql) })
            await foreach (var r in QueryAsync(conn, sql, start, end, ct))
                if (days.TryGetValue(DateOnly.FromDateTime(r.GetDateTime(0)), out var acc))
                    acc.Categories[r.GetString(1)] = acc.Categories.GetValueOrDefault(r.GetString(1)) + (int)r.GetInt64(2);

        // ---- cars online per day (unit_positions, kept Units:TrackKeepDays) ----
        await foreach (var r in QueryAsync(Conn(db), HoursActiveSql, start, end, ct))
            if (days.TryGetValue(DateOnly.FromDateTime(r.GetDateTime(0)), out var acc))
                acc.Hours = Math.Round(r.GetDecimal(1), 1);

        // ---- previous period of the same length, for the change % ----
        var length = to.DayNumber - from.DayNumber + 1;
        var (prevStart, prevEnd) = (ToUtc(from.AddDays(-length)), start);
        decimal previous = 0;
        foreach (var (conn, sql) in new[] { (Conn(db), MainEarningsSql), (Conn(history), HistoryEarningsSql) })
            await foreach (var r in QueryAsync(conn, sql, prevStart, prevEnd, ct))
                previous += r.IsDBNull(0) ? 0 : r.GetDecimal(0);

        var total = days.Values.Sum(d => d.Earnings.Values.Sum());
        var keepDays = config.GetValue("Units:TrackKeepDays", 30);
        return new DashboardResponse(from, to, config["Stats:Currency"] is { Length: > 0 } c ? c : "EUR",
            days.Values.Sum(d => d.Successful), total, Math.Round(total - company, 2), Math.Round(company, 2),
            previous, previous == 0 ? null : Math.Round((total - previous) / previous * 100, 1),
            Ordered(days.Values.SelectMany(d => d.Earnings.Keys)),
            Ordered(days.Values.SelectMany(d => d.Channels.Keys).Concat(radius.Keys.Select(k => k.Source))),
            Ordered(days.Values.SelectMany(d => d.Categories.Keys), last: NoSpecialRequest),
            days.Select(kv => new DashboardDay(kv.Key, kv.Value.Successful, kv.Value.Cancelled, kv.Value.Unhandled,
                kv.Value.NoCustomer, kv.Value.Earnings, kv.Value.Channels, kv.Value.Categories, kv.Value.Hours)).ToList(),
            hours.Select((v, h) => new DashboardHour(h, v[0], v[1])).ToList(),
            radius.OrderBy(kv => kv.Key.Bucket).ThenBy(kv => kv.Key.Source)
                .Select(kv => new DashboardRadius(kv.Key.Bucket, RadiusLabels[kv.Key.Bucket], kv.Key.Source, kv.Value[0], kv.Value[1]))
                .ToList(),
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-keepDays));
    }

    private static List<string> Ordered(IEnumerable<string> names, string? last = null) =>
        names.Distinct().OrderBy(n => n == last || n == NotSet).ThenBy(n => n).ToList();

    /// <summary>Local midnight of a date as UTC.</summary>
    private DateTime ToUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var tz)
            ? TimeZoneInfo.ConvertTimeToUtc(local, tz)
            : DateTime.SpecifyKind(local, DateTimeKind.Utc);
    }

    private static DbConnection Conn(DbContext ctx) => ctx.Database.GetDbConnection();

    private async IAsyncEnumerable<DbDataReader> QueryAsync(DbConnection conn, string sql, DateTime start, DateTime end,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in new (string, object)[] { ("from", start), ("to", end), ("tz", TimeZone) })
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = value;
            cmd.Parameters.Add(p);
        }
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) yield return reader;
    }

    private sealed class DayAcc
    {
        public int Successful, Cancelled, Unhandled, NoCustomer;
        public decimal Hours;
        public Dictionary<string, decimal> Earnings { get; } = [];
        public Dictionary<string, int> Channels { get; } = [];
        public Dictionary<string, int> Categories { get; } = [];

        public void Add(string outcome, int n)
        {
            switch (outcome)
            {
                case "successful": Successful += n; break;
                case "cancelled": Cancelled += n; break;
                case "unhandled": Unhandled += n; break;
                case "no_customer": NoCustomer += n; break;
            }
        }
    }

    // ---- SQL ----
    // GROUPING(day, hour, outcome, source, payment, bucket): bit set = column not grouped (32 16 8 4 2 1)
    private const int GDayOutcome = 16 + 4 + 2 + 1, GDayPayment = 16 + 8 + 4 + 1, GDaySource = 16 + 8 + 2 + 1,
        GHourOutcome = 32 + 4 + 2 + 1, GBucketSourceOutcome = 32 + 16 + 2;

    private const string Aggregate = """
        SELECT GROUPING(day, hour, outcome, source, payment, bucket)::int AS g, day, hour, outcome, source, payment, bucket,
               count(*) AS n,
               COALESCE(sum(price) FILTER (WHERE outcome = 'successful'), 0) AS price,
               COALESCE(sum(price * COALESCE(pct, 0) / 100) FILTER (WHERE outcome = 'successful'), 0) AS company
        FROM (
            SELECT lt::date AS day, extract(hour FROM lt)::int AS hour, outcome, source, payment, price, pct,
                   CASE WHEN dist IS NULL THEN NULL WHEN dist < 500 THEN 0 WHEN dist < 1000 THEN 1 WHEN dist < 1500 THEN 2
                        WHEN dist < 2000 THEN 3 WHEN dist < 3000 THEN 4 WHEN dist < 4000 THEN 5 WHEN dist < 5000 THEN 6
                        ELSE 7 END AS bucket
            FROM base
        ) x
        GROUP BY GROUPING SETS ((day, outcome), (day, payment), (day, source), (hour, outcome), (bucket, source, outcome))
        """;

    private const string Outcome = """
        CASE WHEN r.status = 'completed' THEN 'successful'
             WHEN r.status = 'cancelled' AND r.driver_id IS NULL THEN 'unhandled'
             WHEN r.status = 'cancelled' THEN 'cancelled'
             ELSE 'no_customer' END
        """;

    private const string MainRidesSql = $"""
        WITH base AS (
            SELECT COALESCE(r.pickup_at, r.created_at) AT TIME ZONE @tz AS lt, {Outcome} AS outcome, r.source,
                   COALESCE(p.name, '{NotSet}') AS payment, r.final_price AS price, r.commission_percent AS pct,
                   r.assign_distance_m AS dist
            FROM rides r LEFT JOIN payment_types p ON p.id = r.payment_type_id
            WHERE r.status IN ('completed', 'cancelled', 'no_show')
              AND COALESCE(r.pickup_at, r.created_at) >= @from AND COALESCE(r.pickup_at, r.created_at) < @to
        )
        {Aggregate}
        """;

    private const string HistoryRidesSql = $"""
        WITH base AS (
            SELECT r.ride_at AT TIME ZONE @tz AS lt, {Outcome} AS outcome, r.source,
                   COALESCE(r.payment_type_name, '{NotSet}') AS payment, r.final_price AS price, r.commission_percent AS pct,
                   r.assign_distance_m AS dist
            FROM ride_history r
            WHERE r.ride_at >= @from AND r.ride_at < @to AND r.status IN ('completed', 'cancelled', 'no_show')
        )
        {Aggregate}
        """;

    private const string MainCategoriesSql = $"""
        SELECT (COALESCE(r.pickup_at, r.created_at) AT TIME ZONE @tz)::date AS day, COALESCE(c.name, '{NoSpecialRequest}') AS category,
               count(*) AS n
        FROM rides r
        LEFT JOIN ride_categories rc ON rc.ride_id = r.id
        LEFT JOIN categories c ON c.id = rc.category_id
        WHERE r.status IN ('completed', 'cancelled', 'no_show')
          AND COALESCE(r.pickup_at, r.created_at) >= @from AND COALESCE(r.pickup_at, r.created_at) < @to
        GROUP BY 1, 2
        """;

    private const string HistoryCategoriesSql = $"""
        SELECT (r.ride_at AT TIME ZONE @tz)::date AS day, COALESCE(s.name, '{NoSpecialRequest}') AS category, count(*) AS n
        FROM ride_history r
        LEFT JOIN LATERAL unnest(r.special_requests) AS s(name) ON true
        WHERE r.ride_at >= @from AND r.ride_at < @to AND r.status IN ('completed', 'cancelled', 'no_show')
        GROUP BY 1, 2
        """;

    // a track row is written at least every 60 s while a car reports; gaps over 2 min count as 2 min
    private const string HoursActiveSql = """
        SELECT (recorded_at AT TIME ZONE @tz)::date AS day,
               (sum(LEAST(extract(epoch FROM next_at - recorded_at), 120)) / 3600.0)::numeric AS hours
        FROM (
            SELECT recorded_at, status,
                   lead(recorded_at) OVER (PARTITION BY feed_unit_id ORDER BY recorded_at) AS next_at
            FROM unit_positions
            WHERE recorded_at >= @from AND recorded_at < @to
        ) p
        WHERE status >= 0 AND next_at IS NOT NULL
        GROUP BY 1
        """;

    private const string MainEarningsSql = """
        SELECT sum(final_price) FROM rides
        WHERE status = 'completed' AND COALESCE(pickup_at, created_at) >= @from AND COALESCE(pickup_at, created_at) < @to
        """;

    private const string HistoryEarningsSql = """
        SELECT sum(final_price) FROM ride_history WHERE status = 'completed' AND ride_at >= @from AND ride_at < @to
        """;
}
