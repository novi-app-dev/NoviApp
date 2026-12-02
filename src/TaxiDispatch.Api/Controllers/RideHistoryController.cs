using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Entities.History;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Archived rides in the taxi_history database.</summary>
[Route("api/rides")]
public class RideHistoryController(TaxiDbContext db, HistoryDbContext history, RideArchiver archiver, PhoneNormalizer phones)
    : ApiControllerBase(db)
{
    /// <summary>Archived rides by ride time. from/to are required and at most one year apart.</summary>
    /// <param name="search">Text in the addresses, passenger, client, company, driver or note; "#123" or "123" = ride id.</param>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("history")]
    public async Task<ActionResult<PagedResult<RideHistory>>> GetHistory(DateTime from, DateTime to, int? companyId,
        int? driverId, int? clientId, string? phone, RideStatus? status, int? paymentTypeId, string? search,
        int page = 1, int pageSize = 50)
    {
        if (Filter(from, to, companyId, driverId, clientId, phone, status, paymentTypeId, search) is not { } q)
            return BadRange();
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var total = await q.CountAsync();
        var items = await q.OrderByDescending(r => r.RideAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new PagedResult<RideHistory>(items, total, page, pageSize);
    }

    /// <summary>Sums of the completed archived rides matching the filters (with commission: supervisors only).</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("history/report/totals")]
    public async Task<ActionResult<Services.Reports.RideReportTotals>> HistoryTotals(DateTime from, DateTime to, int? companyId,
        int? driverId, int? clientId, string? phone, RideStatus? status, int? paymentTypeId, string? search,
        CancellationToken ct = default) =>
        Filter(from, to, companyId, driverId, clientId, phone, status, paymentTypeId, search) is { } q
            ? await Services.Reports.RideReport.TotalsAsync(null, q, true, ct)
            : BadRange();

    /// <summary>The filtered archive as Excel or PDF (format = xlsx | pdf).</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("history/report/{format:regex(^(xlsx|pdf)$)}")]
    public async Task<IActionResult> HistoryFile(string format, [FromServices] IConfiguration config, DateTime from, DateTime to,
        int? companyId, int? driverId, int? clientId, string? phone, RideStatus? status, int? paymentTypeId, string? search,
        CancellationToken ct = default) =>
        Filter(from, to, companyId, driverId, clientId, phone, status, paymentTypeId, search) is { } q
            ? await RidesController.ReportFileAsync(this, format, null, q, true, from, to, config, ct)
            : BadRange();

    private ObjectResult BadRange() =>
        Problem(statusCode: 400, title: "from and to are required, to after from, at most one year apart");

    /// <summary>null = bad from / to.</summary>
    private IQueryable<RideHistory>? Filter(DateTime from, DateTime to, int? companyId, int? driverId, int? clientId,
        string? phone, RideStatus? status, int? paymentTypeId, string? search)
    {
        from = from.ToUniversalTime();
        to = to.ToUniversalTime();
        if (to <= from || to > from.AddYears(1) + TimeSpan.FromDays(1)) return null;

        var q = history.Rides.AsNoTracking().Where(r => r.RideAt >= from && r.RideAt < to); // partition pruning
        if (companyId is not null) q = q.Where(r => r.CompanyId == companyId);
        if (driverId is not null) q = q.Where(r => r.DriverId == driverId);
        if (clientId is not null) q = q.Where(r => r.ClientId == clientId);
        if (!string.IsNullOrWhiteSpace(phone))
        {
            var p = phones.Normalize(phone);
            q = q.Where(r => r.Phone == p || r.PassengerPhone == p);
        }
        if (status is not null) q = q.Where(r => r.Status == status);
        if (paymentTypeId is not null) q = q.Where(r => r.PaymentTypeId == paymentTypeId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            if (long.TryParse(s.TrimStart('#'), out var rideId)) q = q.Where(r => r.Id == rideId);
            else
            {
                var like = SearchText.Like(s);
                q = q.Where(r => EF.Functions.ILike(r.PickupAddress, like, "\\")
                    || EF.Functions.ILike(r.DestinationAddress ?? "", like, "\\")
                    || EF.Functions.ILike(r.PassengerName ?? "", like, "\\")
                    || EF.Functions.ILike(r.ClientName ?? "", like, "\\")
                    || EF.Functions.ILike(r.CompanyName ?? "", like, "\\")
                    || EF.Functions.ILike(r.DriverName ?? "", like, "\\")
                    || EF.Functions.ILike(r.Note ?? "", like, "\\"));
            }
        }
        return q;
    }

    /// <summary>Runs the archive job now. afterDays = 0 archives every finished ride (testing / one-off moves).</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPost("archive-now")]
    public async Task<ArchiveResult> ArchiveNow(int afterDays = 90, CancellationToken ct = default) =>
        new(await archiver.ArchiveAsync(Math.Max(afterDays, 0), ct));
}

public record ArchiveResult(int Archived);
