using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Driver and vehicle documents that ran out or run out soon. Only the current document of each kind counts (the one
/// valid longest; older ones are history), and only for active drivers / vehicles. Days are local days (Stats:TimeZone).
/// </summary>
public class DocumentExpiry(TaxiDbContext db, IConfiguration config)
{
    public const int DefaultWarnDays = 30;

    /// <summary>A hidden warning comes back after this many days (user's choice).</summary>
    public const int SnoozeDays = 5;

    /// <summary>Drops the warnings this user hid (until the snooze runs out, and only for the same document number).</summary>
    public async Task<List<ExpiringDocumentDto>> WithoutSnoozedAsync(List<ExpiringDocumentDto> items, int userId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var hidden = (await db.DocumentSnoozes.Where(s => s.UserId == userId && s.Until > now)
                .Select(s => new { s.OwnerKind, s.OwnerId, s.DocumentType, s.DocumentNumber }).ToListAsync(ct))
            .Select(s => (s.OwnerKind, s.OwnerId, s.DocumentType, s.DocumentNumber)).ToHashSet();
        return hidden.Count == 0 ? items
            : items.Where(i => !hidden.Contains((i.OwnerKind, i.OwnerId, i.DocumentType, i.DocumentNumber))).ToList();
    }

    /// <summary>Warn this many days ahead (app_settings DocumentWarnDays, default 30).</summary>
    public static async Task<int> WarnDaysAsync(TaxiDbContext db) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.DocumentWarnDays).Select(s => s.Value).FirstOrDefaultAsync()
            is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : DefaultWarnDays;

    public DateOnly Today()
    {
        var tzId = config["Stats:TimeZone"] is { Length: > 0 } tz ? tz : "Europe/Ljubljana";
        var now = TimeZoneInfo.TryFindSystemTimeZoneById(tzId, out var zone)
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone) : DateTime.UtcNow;
        return DateOnly.FromDateTime(now);
    }

    /// <summary>Current documents valid until today + days or earlier (days = -1: only expired ones). Soonest first.</summary>
    public async Task<List<ExpiringDocumentDto>> FindAsync(int days, int? driverId = null, int? vehicleId = null,
        CancellationToken ct = default)
    {
        var today = Today();
        var limit = today.AddDays(days);

        var drivers = vehicleId is not null && driverId is null ? [] : await db.DriverDocuments
            .Where(d => d.Driver.Active && d.ValidUntil <= limit && (driverId == null || d.DriverId == driverId)
                && !db.DriverDocuments.Any(o => o.DriverId == d.DriverId && o.DocumentType == d.DocumentType
                    && (o.ValidUntil > d.ValidUntil || (o.ValidUntil == d.ValidUntil && o.Id > d.Id))))
            .Select(d => new { d.DriverId, Name = d.Driver.Name + " " + d.Driver.Surname, d.Driver.DriverNumber,
                d.DocumentType, d.DocumentNumber, d.ValidUntil })
            .ToListAsync(ct);

        var vehicles = driverId is not null && vehicleId is null ? [] : await db.VehicleDocuments
            .Where(d => d.Vehicle.Active && d.ValidUntil <= limit && (vehicleId == null || d.VehicleId == vehicleId)
                && !db.VehicleDocuments.Any(o => o.VehicleId == d.VehicleId && o.DocumentType == d.DocumentType
                    && (o.ValidUntil > d.ValidUntil || (o.ValidUntil == d.ValidUntil && o.Id > d.Id))))
            .Select(d => new { d.VehicleId, d.Vehicle.Registration, d.Vehicle.VehicleNumber,
                d.DocumentType, d.DocumentNumber, d.ValidUntil })
            .ToListAsync(ct);

        return drivers
            .Select(d => new ExpiringDocumentDto("Driver", d.DriverId, d.Name, d.DriverNumber, d.DocumentType.ToString(),
                d.DocumentNumber, d.ValidUntil, d.ValidUntil.DayNumber - today.DayNumber))
            .Concat(vehicles.Select(v => new ExpiringDocumentDto("Vehicle", v.VehicleId, v.Registration, v.VehicleNumber,
                v.DocumentType.ToString(), v.DocumentNumber, v.ValidUntil, v.ValidUntil.DayNumber - today.DayNumber)))
            .OrderBy(x => x.ValidUntil).ThenBy(x => x.OwnerName)
            .ToList();
    }
}

/// <param name="OwnerKind">Driver or Vehicle.</param>
/// <param name="OwnerName">Driver's name, or the vehicle's registration.</param>
/// <param name="OwnerNumber">Driver number / vehicle number (call sign).</param>
/// <param name="DaysLeft">Negative = expired that many days ago.</param>
public record ExpiringDocumentDto(string OwnerKind, int OwnerId, string OwnerName, string? OwnerNumber,
    string DocumentType, string DocumentNumber, DateOnly ValidUntil, int DaysLeft);
