using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Statistics for the admin / supervisor dashboard.</summary>
public class StatsController(TaxiDbContext db, DashboardStats stats) : ApiControllerBase(db)
{
    /// <summary>
    /// Dashboard for local days from..to (inclusive, at most 366 days), live and archived rides together.
    /// Default: the last 7 days including today.
    /// </summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("dashboard")]
    public async Task<ActionResult<DashboardResponse>> Dashboard(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var end = to ?? DateOnly.FromDateTime(DateTime.Now);
        var start = from ?? end.AddDays(-6);
        if (start > end || end.DayNumber - start.DayNumber > 365)
            return Problem(statusCode: 400, title: "from must not be after to, and the period at most 366 days");
        return await stats.GetAsync(start, end, ct);
    }
}
