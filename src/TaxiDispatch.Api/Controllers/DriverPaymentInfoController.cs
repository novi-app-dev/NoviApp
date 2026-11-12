using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Bank and tax details of a driver (one per driver). Supervisor/Administrator only, also for reading.</summary>
[Route("api/drivers/{driverId:int}/payment-info")]
[Authorize(Policy = Policies.Supervisor)]
public class DriverPaymentInfoController(TaxiDbContext db) : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<ActionResult<DriverPaymentInfoDto>> Get(int driverId) =>
        await Db.DriverPaymentInfos.Where(p => p.DriverId == driverId).Select(DriverPaymentInfoDto.Projection)
            .FirstOrDefaultAsync() is { } dto ? dto : NotFound();

    /// <summary>Creates or replaces the driver's payment info.</summary>
    [HttpPut]
    public async Task<IActionResult> Put(int driverId, DriverPaymentInfoRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Drivers.AnyAsync(d => d.Id == driverId)) return NotFound();

        var p = await Db.DriverPaymentInfos.FirstOrDefaultAsync(x => x.DriverId == driverId);
        if (p is null)
        {
            p = new DriverPaymentInfo { DriverId = driverId, CreatedById = userId, CreatedAt = DateTime.UtcNow };
            Db.DriverPaymentInfos.Add(p);
        }
        else
        {
            p.UpdatedById = userId;
            p.UpdatedAt = DateTime.UtcNow;
        }
        p.AccountHolder = req.AccountHolder;
        p.Iban = req.Iban.Replace(" ", "").ToUpperInvariant();
        p.Bic = string.IsNullOrWhiteSpace(req.Bic) ? null : req.Bic.Replace(" ", "").ToUpperInvariant();
        p.BankName = req.BankName;
        p.TaxNumber = req.TaxNumber;
        p.VatPayer = req.VatPayer;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(int driverId) =>
        await Db.DriverPaymentInfos.Where(p => p.DriverId == driverId).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
}

public record DriverPaymentInfoDto(int Id, int DriverId, string AccountHolder, string Iban, string? Bic,
    string? BankName, string? TaxNumber, bool VatPayer,
    int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt)
{
    public static readonly System.Linq.Expressions.Expression<Func<DriverPaymentInfo, DriverPaymentInfoDto>> Projection =
        p => new DriverPaymentInfoDto(p.Id, p.DriverId, p.AccountHolder, p.Iban, p.Bic, p.BankName, p.TaxNumber,
            p.VatPayer, p.CreatedById, p.CreatedAt, p.UpdatedById, p.UpdatedAt);
}

public record DriverPaymentInfoRequest(
    [Required, MaxLength(200)] string AccountHolder,
    [Required, RegularExpression(@"^\s*[A-Za-z]{2}\d{2}[A-Za-z0-9 ]{10,36}\s*$", ErrorMessage = "Not a valid IBAN")] string Iban,
    [RegularExpression(@"^\s*[A-Za-z]{6}[A-Za-z0-9]{2}([A-Za-z0-9]{3})?\s*$", ErrorMessage = "Not a valid BIC")] string? Bic,
    [MaxLength(100)] string? BankName,
    [MaxLength(20)] string? TaxNumber,
    bool VatPayer);
