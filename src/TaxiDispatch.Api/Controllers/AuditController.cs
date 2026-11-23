using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Change history of drivers, vehicles (each with its documents) and rides, from the shadow tables. Supervisors.</summary>
[Authorize(Policy = Policies.Supervisor)]
public class AuditController(TaxiDbContext db, AuditLog audit) : ApiControllerBase(db)
{
    /// <param name="entity">drivers, vehicles or rides.</param>
    /// <returns>Newest first, at most 500 lines: who, when, insert / update / delete and each changed field old → new.</returns>
    [HttpGet("{entity}/{id:long}")]
    public async Task<ActionResult<List<AuditEntryDto>>> Get(string entity, long id, CancellationToken ct) =>
        AuditLog.Knows(entity) ? await audit.ForAsync(entity, id, ct) : NotFound();
}
