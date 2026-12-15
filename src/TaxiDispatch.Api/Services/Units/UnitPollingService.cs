using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Units;

/// <summary>
/// Reads the position feed every Units:PollSeconds (default 5), updates <see cref="UnitTracker"/> and appends
/// the track to unit_positions: a row when a car moved at least 20 m, changed status, or 60 s after its last row.
/// Keeps daily partitions: creates today's and tomorrow's, drops those older than Units:TrackKeepDays (default 30).
/// </summary>
public class UnitPollingService(
    UnitFeedClient feed, UnitTracker tracker, StandQueue stands, ZoneQueue zones, DispatchNotifier notify, IServiceScopeFactory scopes, IConfiguration config,
    ILogger<UnitPollingService> log) : BackgroundService
{
    private const double MinMoveMeters = 20;
    private static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan VehicleCacheFor = TimeSpan.FromSeconds(60);

    private readonly Dictionary<int, (double Lat, double Lng, int Status, DateTime At)> _lastSaved = [];
    private Dictionary<string, int> _vehicles = [];
    private DateTime _vehiclesLoadedAt = DateTime.MinValue;
    private DateOnly? _partitionsCheckedFor;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // the driver app's positions are read here too, so the loop also runs without the feed
        var appCars = config.GetValue("Units:AppPositions", true);
        if (!feed.Enabled)
        {
            log.LogInformation("Unit position feed is off (Units:FeedUrl is empty)");
            if (!appCars) return;
        }
        var period = TimeSpan.FromSeconds(Math.Max(1, config.GetValue("Units:PollSeconds", 5)));
        using var timer = new PeriodicTimer(period);
        do
        {
            try
            {
                await PollAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Saving unit positions failed");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task PollAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
        var app = config.GetValue("Units:AppPositions", true) ? await AppUnits.LoadAsync(db, DateTime.UtcNow, ct) : [];
        var units = feed.Enabled ? await feed.GetAsync(ct) : [];
        if (units is null)
        {
            tracker.Fail();
            await notify.UnitsChanged();
            return;
        }
        var demo = config.GetValue("Units:DemoUnits", 0);
        if (demo > 0 && feed.Enabled) units.AddRange(DemoUnits.Generate(demo, DateTime.UtcNow));
        units = AppUnits.Merge(units, app);
        tracker.Update(units);
        try { await stands.UpdateAsync(units, DateTime.UtcNow, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Updating stand queues failed"); }
        try { await zones.UpdateAsync(units, DateTime.UtcNow, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Updating zone queues failed"); }
        await notify.UnitsChanged();

        var now = DateTime.UtcNow;

        var today = DateOnly.FromDateTime(now);
        if (_partitionsCheckedFor != today)
        {
            await MaintainPartitionsAsync(db, today, ct);
            _partitionsCheckedFor = today;
        }
        if (now - _vehiclesLoadedAt > VehicleCacheFor)
        {
            _vehicles = await db.Vehicles.AsNoTracking()
                .Where(v => v.Active && v.VehicleNumber != null)
                .ToDictionaryAsync(v => v.VehicleNumber!, v => v.Id, ct);
            _vehiclesLoadedAt = now;
        }

        foreach (var u in units)
        {
            if (_lastSaved.TryGetValue(u.FeedId, out var last) && last.Status == u.Status && now - last.At < MaxGap
                && DistanceMeters(last.Lat, last.Lng, u.Lat, u.Lng) < MinMoveMeters)
                continue;
            db.UnitPositions.Add(new UnitPosition
            {
                RecordedAt = now, FeedUnitId = u.FeedId, UnitTitle = u.Title,
                VehicleId = _vehicles.TryGetValue(u.Title, out var vid) ? vid : null,
                Lat = Math.Round((decimal)u.Lat, 6), Lng = Math.Round((decimal)u.Lng, 6),
                Heading = u.Heading, Status = (short)Math.Clamp(u.Status, short.MinValue, short.MaxValue)
            });
            _lastSaved[u.FeedId] = (u.Lat, u.Lng, u.Status, now);
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task MaintainPartitionsAsync(TaxiDbContext db, DateOnly today, CancellationToken ct)
    {
        foreach (var day in new[] { today, today.AddDays(1) })
        {
            var from = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var to = day.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            // identifiers can't be parameters; all parts come from a date, never from user input
#pragma warning disable EF1002, EF1003
            await db.Database.ExecuteSqlRawAsync(
                $"CREATE TABLE IF NOT EXISTS {PartitionName(day)} PARTITION OF unit_positions " +
                $"FOR VALUES FROM ('{from} 00:00:00+00') TO ('{to} 00:00:00+00')", ct);
#pragma warning restore EF1002, EF1003
        }

        var keepFrom = today.AddDays(-Math.Max(1, config.GetValue("Units:TrackKeepDays", 30)));
        var partitions = await db.Database.SqlQueryRaw<string>(
            "SELECT c.relname AS \"Value\" FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid " +
            "WHERE i.inhparent = 'unit_positions'::regclass").ToListAsync(ct);
        foreach (var name in partitions)
        {
            if (!DateOnly.TryParseExact(name.Replace("unit_positions_", ""), "yyyy_MM_dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var day) || day >= keepFrom) continue;
#pragma warning disable EF1002, EF1003
            await db.Database.ExecuteSqlRawAsync($"DROP TABLE IF EXISTS {PartitionName(day)}", ct);
#pragma warning restore EF1002, EF1003
            log.LogInformation("Dropped unit track partition {Name}", name);
        }
    }

    private static string PartitionName(DateOnly day) => $"unit_positions_{day:yyyy_MM_dd}";

    /// <summary>Haversine distance.</summary>
    public static double DistanceMeters(double lat1, double lng1, double lat2, double lng2)
    {
        const double r = 6_371_000;
        double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLng = Rad(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * r * Math.Asin(Math.Sqrt(a));
    }
}
