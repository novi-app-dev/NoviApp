using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

public class TariffsController(TaxiDbContext db) : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<List<Tariff>> GetAll() =>
        await Db.Tariffs.AsNoTracking().OrderBy(t => t.Name).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Tariff>> Get(int id) =>
        await Db.Tariffs.FindAsync(id) is { } t ? t : NotFound();

    [HttpGet("default")]
    public async Task<ActionResult<Tariff>> GetDefault() =>
        await Db.Tariffs.AsNoTracking().FirstOrDefaultAsync(t => t.IsDefault) is { } t ? t : NotFound();

    [Authorize(Policy = Policies.Admin)]
    [HttpPost]
    public async Task<ActionResult<Tariff>> Create(TariffRequest req)
    {
        var t = new Tariff();
        req.ApplyTo(t);
        await using var tx = await Db.Database.BeginTransactionAsync();
        if (t.IsDefault) await ClearDefaultAsync();
        Db.Tariffs.Add(t);
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
        return CreatedAtAction(nameof(Get), new { id = t.Id }, t);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, TariffRequest req)
    {
        var t = await Db.Tariffs.FindAsync(id);
        if (t is null) return NotFound();
        req.ApplyTo(t);
        await using var tx = await Db.Database.BeginTransactionAsync();
        if (t.IsDefault) await ClearDefaultAsync(exceptId: id);
        await Db.SaveChangesAsync();
        await tx.CommitAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) =>
        await Db.Tariffs.Where(t => t.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();

    /// <summary>Marking a tariff as default un-marks the previous one, instead of failing on the unique index.</summary>
    private Task<int> ClearDefaultAsync(int? exceptId = null) =>
        Db.Tariffs.Where(t => t.IsDefault && t.Id != exceptId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsDefault, false));
}

public record TariffRequest(
    [Required, MaxLength(100)] string Name,
    [Range(0, 999999)] decimal StartFee,
    [Range(0, 999999)] decimal PriceKm,
    [Range(0, 999999)] decimal WaitTimeHour,
    [Range(0, 999999)] decimal MinDistance = 0,
    [Range(0, 100)] decimal PriceEstimationPercentageMargin = 0,
    bool IsDefault = false)
{
    public void ApplyTo(Tariff t)
    {
        t.Name = Name;
        t.StartFee = StartFee;
        t.PriceKm = PriceKm;
        t.WaitTimeHour = WaitTimeHour;
        t.MinDistance = MinDistance;
        t.PriceEstimationPercentageMargin = PriceEstimationPercentageMargin;
        t.IsDefault = IsDefault;
    }
}
