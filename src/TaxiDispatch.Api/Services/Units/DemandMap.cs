using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Units;

/// <summary>One hexagon of the driver heat map: its centre and how busy it is (1 warm, 2 hot, 3 very hot).</summary>
public record HeatCell(double Lat, double Lng, int Level);

public record HeatMapDto(double CellMeters, double RefLat, List<HeatCell> Cells, DateTime At);

/// <summary>
/// Driver heat map, "busy areas" (user's choices: demand compared with free cars, hexagons, admin switch + driver toggle).
/// Demand per hexagon = orders expected now (same local weekday, now −30 min … +60 min, over the last
/// <c>HeatMap:Weeks</c> weeks of rides + ride_history pickups, deleted ones left out, cancelled / unhandled counted:
/// that was demand too) ÷ weeks, plus 2 for each order waiting for a car now. Heat = demand ÷ (1 + free cars there).
/// A hexagon shows only with ≥ 3 past orders or a waiting order (no single customer's address); levels are absolute:
/// heat &lt; 1 → 1, &lt; 2 → 2, else 3. Cached <c>HeatMap:CacheSeconds</c> (120) for all drivers. Only levels leave the server.
/// </summary>
public class DemandMap(IServiceScopeFactory scopes, UnitTracker tracker, IConfiguration config)
{
    public const int WaitingWeight = 2;
    public const int MinPastOrders = 3;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private HeatMapDto? _cached;

    private HexGrid Grid => new(config.GetValue("HeatMap:CellMeters", 500.0));
    private int Weeks => Math.Clamp(config.GetValue("HeatMap:Weeks", 8), 1, 52);
    private TimeSpan CacheFor => TimeSpan.FromSeconds(config.GetValue("HeatMap:CacheSeconds", 120));
    private string TimeZone => config["Stats:TimeZone"] is { Length: > 0 } tz ? tz : "Europe/Ljubljana";

    public async Task<HeatMapDto> GetAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (_cached is { } c && now - c.At < CacheFor) return c;
        await _lock.WaitAsync(ct);
        try
        {
            if (_cached is { } again && now - again.At < CacheFor) return again;
            return _cached = await BuildAsync(now, ct);
        }
        finally { _lock.Release(); }
    }

    private async Task<HeatMapDto> BuildAsync(DateTime now, CancellationToken ct)
    {
        var grid = Grid;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
        var history = scope.ServiceProvider.GetRequiredService<HistoryDbContext>();

        // the same local weekday and time window in each of the last weeks, as UTC ranges
        var tz = TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var z) ? z : TimeZoneInfo.Utc;
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(now, tz);
        var starts = new DateTime[Weeks];
        var ends = new DateTime[Weeks];
        for (var w = 0; w < Weeks; w++)
        {
            var local = localNow.AddDays(-7 * (w + 1));
            starts[w] = ToUtc(local.AddMinutes(-30), tz);
            ends[w] = ToUtc(local.AddMinutes(60), tz);
        }

        var past = new Dictionary<(int, int), int>();
        foreach (var (conn, sql) in new[] { (db.Database.GetDbConnection(), MainSql), (history.Database.GetDbConnection(), HistorySql) })
            foreach (var (lat, lng) in await PointsAsync(conn, sql, starts, ends, ct))
            {
                var cell = grid.Cell(lat, lng);
                past[cell] = past.GetValueOrDefault(cell) + 1;
            }

        var dueBy = now.AddMinutes(30);
        var waiting = (await db.Rides.AsNoTracking()
                .Where(r => r.Status == RideStatus.Ordered && r.PickupLat != null && r.PickupLng != null
                    && (r.PickupAt == null || r.PickupAt <= dueBy))
                .Select(r => new { r.PickupLat, r.PickupLng }).ToListAsync(ct))
            .GroupBy(r => grid.Cell((double)r.PickupLat!, (double)r.PickupLng!))
            .ToDictionary(g => g.Key, g => g.Count());

        var free = tracker.Current.Units.Where(u => u.Status == 0)
            .GroupBy(u => grid.Cell(u.Lat, u.Lng)).ToDictionary(g => g.Key, g => g.Count());

        var cells = new List<HeatCell>();
        foreach (var cell in past.Keys.Where(k => past[k] >= MinPastOrders).Union(waiting.Keys))
        {
            var demand = (double)past.GetValueOrDefault(cell) / Weeks + WaitingWeight * waiting.GetValueOrDefault(cell);
            var heat = demand / (1 + free.GetValueOrDefault(cell));
            var (lat, lng) = grid.Center(cell.Item1, cell.Item2);
            cells.Add(new HeatCell(Math.Round(lat, 6), Math.Round(lng, 6), Level(heat)));
        }
        return new HeatMapDto(grid.CellMeters, HexGrid.RefLat, cells, now);
    }

    /// <summary>Expected orders per (free car + 1): under 1 warm, under 2 hot, else very hot.</summary>
    public static int Level(double heat) => heat < 1 ? 1 : heat < 2 ? 2 : 3;

    private static DateTime ToUtc(DateTime local, TimeZoneInfo tz) =>
        tz == TimeZoneInfo.Utc ? DateTime.SpecifyKind(local, DateTimeKind.Utc)
            : TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);

    private const string MainSql = """
        SELECT r.pickup_lat::float8, r.pickup_lng::float8
        FROM rides r JOIN unnest(@starts, @ends) AS w(s, e) ON r.created_at >= w.s AND r.created_at < w.e
        WHERE r.pickup_lat IS NOT NULL AND r.pickup_lng IS NOT NULL AND r.status <> 'deleted'
        """;

    private const string HistorySql = """
        SELECT h.pickup_lat::float8, h.pickup_lng::float8
        FROM ride_history h JOIN unnest(@starts, @ends) AS w(s, e) ON h.ride_at >= w.s AND h.ride_at < w.e
        WHERE h.pickup_lat IS NOT NULL AND h.pickup_lng IS NOT NULL AND h.status <> 'deleted'
        """;

    private static async Task<List<(double, double)>> PointsAsync(DbConnection conn, string sql, DateTime[] starts, DateTime[] ends,
        CancellationToken ct)
    {
        var opened = conn.State != System.Data.ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.Add(new NpgsqlParameter("starts", starts));
            cmd.Parameters.Add(new NpgsqlParameter("ends", ends));
            var list = new List<(double, double)>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add((r.GetDouble(0), r.GetDouble(1)));
            return list;
        }
        finally
        {
            if (opened) await conn.CloseAsync();
        }
    }
}
