using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Change history from the shadow tables: drivers, vehicles (each with its documents), rides, companies (with their
/// special requests), tariffs, payment types and the system settings for supervisors; users for administrators only
/// (user's choice).
/// </summary>
[Authorize(Policy = Policies.Supervisor)]
public class AuditController(TaxiDbContext db, AuditLog audit) : ApiControllerBase(db)
{
    /// <param name="entity">drivers, vehicles, rides, companies, tariffs, users or paymenttypes.</param>
    /// <returns>Newest first, at most 500 lines: who, when, insert / update / delete and each changed field old → new.</returns>
    [HttpGet("{entity}/{id:long}")]
    public async Task<ActionResult<List<AuditEntryDto>>> Get(string entity, long id, CancellationToken ct)
    {
        if (!AuditLog.Knows(entity)) return NotFound();
        if (entity == "users" && !User.IsInRole(Roles.Administrator)) return Forbid();
        return await audit.ForAsync(entity, id, ct);
    }

    /// <summary>System settings (app_settings keys + invoice settings), newest first, at most 500 lines.</summary>
    [HttpGet("settings")]
    public async Task<ActionResult<List<AuditEntryDto>>> Settings(CancellationToken ct) => await audit.SettingsAsync(ct);
}
