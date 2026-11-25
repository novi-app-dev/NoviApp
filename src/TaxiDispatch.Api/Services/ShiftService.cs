using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Driver shifts (driver_shifts + unit_states). User's choices: a new login on a car takes it over (the running shift
/// ends with reason takeover); a shift whose app stays silent for ShiftTimeoutMinutes ends with reason timeout at the
/// last time the app was seen (unit_states.updated_at); totals are computed when a shift ends.
/// The driver app's car login / logout / heartbeat endpoints (built with the app) call this.
/// </summary>
public class ShiftService(TaxiDbContext db, ILogger<ShiftService> log)
{
    public const int DefaultTimeoutMinutes = 30;

    public static async Task<int> TimeoutMinutesAsync(TaxiDbContext db) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.ShiftTimeoutMinutes).Select(s => s.Value).FirstOrDefaultAsync()
            is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : DefaultTimeoutMinutes;

    /// <summary>
    /// Driver logs in to a car. The same driver logging in to the same car again keeps the running shift (new device id);
    /// otherwise the car's running shift and the driver's running shift in another car end (takeover) and a new one starts.
    /// </summary>
    public async Task<DriverShift> StartAsync(int driverId, int vehicleId, string? deviceId, DateTime? at = null)
    {
        var now = at ?? DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync();
        var running = await db.DriverShifts
            .Where(s => s.EndedAt == null && (s.VehicleId == vehicleId || s.DriverId == driverId)).ToListAsync();

        if (running.FirstOrDefault(s => s.DriverId == driverId && s.VehicleId == vehicleId) is { } same)
        {
            same.DeviceId = deviceId;
            await UpsertStateAsync(vehicleId, same, now);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return same;
        }

        foreach (var old in running)
        {
            await EndCoreAsync(old, ShiftEndReason.Takeover, now);
            log.LogInformation("Shift {ShiftId} (driver {DriverId}, vehicle {VehicleId}) taken over by driver {NewDriver} in vehicle {NewVehicle}",
                old.Id, old.DriverId, old.VehicleId, driverId, vehicleId);
        }
        await db.SaveChangesAsync(); // ends + clears the old unit states before the unique driver / vehicle rows are reused

        var shift = new DriverShift { DriverId = driverId, VehicleId = vehicleId, DeviceId = deviceId, StartedAt = now };
        db.DriverShifts.Add(shift);
        await db.SaveChangesAsync();
        await UpsertStateAsync(vehicleId, shift, now);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return shift;
    }

    /// <summary>Ends a running shift (logout / admin) and fills its totals; an already ended shift is left as it is.</summary>
    public async Task<DriverShift?> EndAsync(long shiftId, ShiftEndReason reason, DateTime? at = null)
    {
        var shift = await db.DriverShifts.FindAsync(shiftId);
        if (shift is null || shift.EndedAt != null) return shift;
        await EndCoreAsync(shift, reason, at ?? DateTime.UtcNow);
        await db.SaveChangesAsync();
        return shift;
    }

    /// <summary>The driver's running shift, or null when he is not logged in to a car.</summary>
    public Task<DriverShift?> RunningAsync(int driverId) =>
        db.DriverShifts.FirstOrDefaultAsync(s => s.DriverId == driverId && s.EndedAt == null);

    /// <summary>Pause button: the running shift goes on pause (already on pause = unchanged). Null = no running shift.</summary>
    public async Task<DriverShift?> PauseAsync(int driverId, DateTime? at = null)
    {
        if (await RunningAsync(driverId) is not { } shift) return null;
        if (shift.PauseStartedAt is null)
        {
            shift.PauseStartedAt = at ?? DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        return shift;
    }

    /// <summary>Back from pause: the pause's time is added to pause_seconds (not on pause = unchanged). Null = no running shift.</summary>
    public async Task<DriverShift?> ResumeAsync(int driverId, DateTime? at = null)
    {
        if (await RunningAsync(driverId) is not { } shift) return null;
        if (shift.PauseStartedAt is not null)
        {
            ClosePause(shift, at ?? DateTime.UtcNow);
            await db.SaveChangesAsync();
        }
        return shift;
    }

    private static void ClosePause(DriverShift shift, DateTime at)
    {
        if (shift.PauseStartedAt is not { } since) return;
        shift.PauseSeconds += Math.Max(0, (int)Math.Round((at - since).TotalSeconds));
        shift.PauseStartedAt = null;
    }

    /// <summary>
    /// Ends the running shifts whose app has been silent for longer than the timeout, at the time it was last seen
    /// (the car's unit_states.updated_at while it belongs to the shift, else the shift start). Returns how many ended.
    /// </summary>
    public async Task<int> EndSilentAsync(DateTime? now = null)
    {
        var cutoff = (now ?? DateTime.UtcNow).AddMinutes(-await TimeoutMinutesAsync(db));
        var silent = await db.DriverShifts
            .Where(s => s.EndedAt == null)
            .Select(s => new
            {
                Shift = s,
                LastSeen = db.UnitStates.Where(u => u.ShiftId == s.Id).Select(u => (DateTime?)u.UpdatedAt).FirstOrDefault()
            })
            .ToListAsync();
        var ended = 0;
        foreach (var x in silent)
        {
            var lastSeen = x.LastSeen is { } seen && seen > x.Shift.StartedAt ? seen : x.Shift.StartedAt;
            if (lastSeen >= cutoff) continue;
            await EndCoreAsync(x.Shift, ShiftEndReason.Timeout, lastSeen);
            ended++;
        }
        if (ended > 0)
        {
            await db.SaveChangesAsync();
            log.LogInformation("Ended {Count} silent driver shifts", ended);
        }
        return ended;
    }

    private async Task EndCoreAsync(DriverShift shift, ShiftEndReason reason, DateTime at)
    {
        shift.EndedAt = at < shift.StartedAt ? shift.StartedAt : at;
        shift.EndReason = reason;
        ClosePause(shift, shift.EndedAt.Value); // a pause still running counts until the end
        await FillTotalsAsync(shift);
        // the car has nobody logged in any more
        foreach (var state in await db.UnitStates.Where(u => u.ShiftId == shift.Id).ToListAsync())
        {
            state.ShiftId = null;
            state.DriverId = null;
            state.UpdatedAt = shift.EndedAt.Value;
        }
    }

    /// <summary>
    /// Totals of the shift's time span for its driver. Offered = the ride was offered to him (status assigning with his
    /// driver id, from rides_audit); accepted = it became assigned with him; completed / money = his rides completed in
    /// the span (price by payment type code CASH / CARD / INV); street pickups = his Street rides created in the span.
    /// </summary>
    private async Task FillTotalsAsync(DriverShift s)
    {
        var from = s.StartedAt;
        var to = s.EndedAt!.Value;
        var driver = s.DriverId.ToString(CultureInfo.InvariantCulture);

        s.RidesOffered = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM rides_audit
            WHERE operation = 'update' AND changed_at >= {from} AND changed_at <= {to}
              AND data->>'status' = 'assigning' AND data->>'driver_id' = {driver}
              AND ('status' = ANY(changed_fields) OR 'driver_id' = ANY(changed_fields))
            """).SingleAsync();
        s.RidesAccepted = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM rides_audit
            WHERE operation = 'update' AND changed_at >= {from} AND changed_at <= {to}
              AND data->>'status' = 'assigned' AND data->>'driver_id' = {driver} AND 'status' = ANY(changed_fields)
            """).SingleAsync();

        var completed = await db.Rides
            .Where(r => r.DriverId == s.DriverId && r.Status == RideStatus.Completed && r.CompletedAt >= from && r.CompletedAt <= to)
            .Select(r => new { Price = r.FinalPrice ?? 0, Code = r.PaymentType == null ? null : r.PaymentType.Code })
            .ToListAsync();
        s.RidesCompleted = completed.Count;
        s.Earned = completed.Sum(r => r.Price);
        s.Cash = completed.Where(r => r.Code == "CASH").Sum(r => r.Price);
        s.Card = completed.Where(r => r.Code == "CARD").Sum(r => r.Price);
        s.Invoice = completed.Where(r => r.Code == "INV").Sum(r => r.Price);
        s.StreetPickups = await db.Rides.CountAsync(r =>
            r.DriverId == s.DriverId && r.Source == RideSource.Street && r.CreatedAt >= from && r.CreatedAt <= to);
    }

    /// <summary>The car's current-state row now belongs to this shift (created when the car has none yet).</summary>
    private async Task UpsertStateAsync(int vehicleId, DriverShift shift, DateTime now)
    {
        var state = await db.UnitStates.FindAsync(vehicleId);
        if (state is null) db.UnitStates.Add(state = new UnitState { VehicleId = vehicleId, Status = 0 });
        state.ShiftId = shift.Id;
        state.DriverId = shift.DriverId;
        state.DeviceId = shift.DeviceId;
        state.UpdatedAt = now;
    }
}

/// <summary>Ends silent driver shifts every minute (Shifts:TimeoutCheck = false turns it off).</summary>
public class ShiftTimeoutService(IServiceScopeFactory scopes, IConfiguration config, ILogger<ShiftTimeoutService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("Shifts:TimeoutCheck", true)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ShiftService>().EndSilentAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Ending silent driver shifts failed");
            }
        }
    }
}
