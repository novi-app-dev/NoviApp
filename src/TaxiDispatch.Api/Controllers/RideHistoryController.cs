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
        from = from.ToUniversalTime();
        to = to.ToUniversalTime();
        if (to <= from || to > from.AddYears(1) + TimeSpan.FromDays(1))
            return Problem(statusCode: 400, title: "from and to are required, to after from, at most one year apart");
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);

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
        var total = await q.CountAsync();
        var items = await q.OrderByDescending(r => r.RideAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return new PagedResult<RideHistory>(items, total, page, pageSize);
    }

    /// <summary>Runs the archive job now. afterDays = 0 archives every finished ride (testing / one-off moves).</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPost("archive-now")]
    public async Task<ArchiveResult> ArchiveNow(int afterDays = 90, CancellationToken ct = default) =>
        new(await archiver.ArchiveAsync(Math.Max(afterDays, 0), ct));
}

public record ArchiveResult(int Archived);
