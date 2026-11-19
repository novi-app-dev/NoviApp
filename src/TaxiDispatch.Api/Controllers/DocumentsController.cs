using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Documents across all drivers and vehicles (the per-owner lists are under drivers/{id} and vehicles/{id}).</summary>
public class DocumentsController(TaxiDbContext db, DocumentExpiry expiry) : ApiControllerBase(db)
{
    /// <summary>
    /// Current driver / vehicle documents that are expired or expire within <paramref name="days"/>
    /// (default: the DocumentWarnDays setting, 30). Active drivers and vehicles only. Any staff.
    /// Warnings the calling user hid (POST snooze) are left out until they come back.
    /// </summary>
    [HttpGet("expiring")]
    public async Task<ExpiringDocuments> Expiring(int? days, CancellationToken ct)
    {
        var d = Math.Clamp(days ?? await DocumentExpiry.WarnDaysAsync(Db), 0, 365);
        var items = await expiry.FindAsync(d, ct: ct);
        if (await ActingUserIdAsync() is int userId) items = await expiry.WithoutSnoozedAsync(items, userId, ct);
        return new(d, expiry.Today(), items);
    }

    /// <summary>
    /// Hides these warnings for the calling user for <see cref="DocumentExpiry.SnoozeDays"/> days ("remind me again in 5 days").
    /// A renewed document (new number) warns again right away.
    /// </summary>
    [HttpPost("snooze")]
    public async Task<ActionResult<SnoozeResult>> Snooze(SnoozeRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var now = DateTime.UtcNow;
        var until = now.AddDays(DocumentExpiry.SnoozeDays);
        var existing = (await Db.DocumentSnoozes.Where(s => s.UserId == userId).ToListAsync())
            .ToDictionary(s => (s.OwnerKind, s.OwnerId, s.DocumentType));
        foreach (var i in req.Items.DistinctBy(i => (i.OwnerKind, i.OwnerId, i.DocumentType)))
        {
            if (!existing.TryGetValue((i.OwnerKind, i.OwnerId, i.DocumentType), out var row))
                Db.DocumentSnoozes.Add(row = new DocumentSnooze
                {
                    UserId = userId, OwnerKind = i.OwnerKind, OwnerId = i.OwnerId, DocumentType = i.DocumentType, CreatedAt = now,
                });
            row.DocumentNumber = i.DocumentNumber;
            row.Until = until;
        }
        await Db.SaveChangesAsync();
        return new SnoozeResult(until);
    }
}

public record ExpiringDocuments(int Days, DateOnly Today, List<ExpiringDocumentDto> Items);

public record SnoozeItem(
    [Required, RegularExpression("^(Driver|Vehicle)$")] string OwnerKind,
    int OwnerId,
    [Required, MaxLength(30)] string DocumentType,
    [Required, MaxLength(50)] string DocumentNumber);

public record SnoozeRequest([Required, MinLength(1), MaxLength(1000)] List<SnoozeItem> Items);

public record SnoozeResult(DateTime Until);
