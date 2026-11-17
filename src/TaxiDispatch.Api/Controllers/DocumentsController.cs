using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Documents across all drivers and vehicles (the per-owner lists are under drivers/{id} and vehicles/{id}).</summary>
public class DocumentsController(TaxiDbContext db, DocumentExpiry expiry) : ApiControllerBase(db)
{
    /// <summary>
    /// Current driver / vehicle documents that are expired or expire within <paramref name="days"/>
    /// (default: the DocumentWarnDays setting, 30). Active drivers and vehicles only. Any staff.
    /// </summary>
    [HttpGet("expiring")]
    public async Task<ExpiringDocuments> Expiring(int? days, CancellationToken ct)
    {
        var d = Math.Clamp(days ?? await DocumentExpiry.WarnDaysAsync(Db), 0, 365);
        return new(d, expiry.Today(), await expiry.FindAsync(d, ct: ct));
    }
}

public record ExpiringDocuments(int Days, DateOnly Today, List<ExpiringDocumentDto> Items);
