using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

public class PaymentTypesController(TaxiDbContext db) : ApiControllerBase(db)
{
    /// <param name="callCenter">true = only types a dispatcher can pick</param>
    /// <param name="user">true = only types an end user can pick</param>
    [HttpGet]
    public async Task<List<PaymentType>> GetAll(bool? callCenter, bool? user)
    {
        var q = Db.PaymentTypes.AsNoTracking();
        if (callCenter is not null) q = q.Where(p => p.CallCenter == callCenter);
        if (user is not null) q = q.Where(p => p.User == user);
        return await q.OrderBy(p => p.Name).ToListAsync();
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PaymentType>> Get(int id) =>
        await Db.PaymentTypes.FindAsync(id) is { } p ? p : NotFound();

    [Authorize(Policy = Policies.Admin)]
    [HttpPost]
    public async Task<ActionResult<PaymentType>> Create(PaymentTypeRequest req)
    {
        var p = new PaymentType();
        req.ApplyTo(p);
        Db.PaymentTypes.Add(p);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = p.Id }, p);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, PaymentTypeRequest req)
    {
        var p = await Db.PaymentTypes.FindAsync(id);
        if (p is null) return NotFound();
        req.ApplyTo(p);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) =>
        await Db.PaymentTypes.Where(p => p.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
}

public record PaymentTypeRequest(
    [Required, MaxLength(20)] string Code,
    [Required, MaxLength(50)] string Name,
    bool CallCenter = true,
    bool User = true)
{
    public void ApplyTo(PaymentType p)
    {
        p.Code = Code;
        p.Name = Name;
        p.CallCenter = CallCenter;
        p.User = User;
    }
}
