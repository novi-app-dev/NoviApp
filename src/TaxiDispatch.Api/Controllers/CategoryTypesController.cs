using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>'Driver' and 'Vehicle' are seeded by the migration (ids 1 and 2).</summary>
public class CategoryTypesController(TaxiDbContext db) : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<List<CategoryType>> GetAll() =>
        await Db.CategoryTypes.AsNoTracking().OrderBy(t => t.Id).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CategoryType>> Get(int id) =>
        await Db.CategoryTypes.FindAsync(id) is { } t ? t : NotFound();

    [Authorize(Policy = Policies.Admin)]
    [HttpPost]
    public async Task<ActionResult<CategoryType>> Create(CategoryTypeRequest req)
    {
        var t = new CategoryType { Type = req.Type, Description = req.Description };
        Db.CategoryTypes.Add(t);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = t.Id }, t);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, CategoryTypeRequest req)
    {
        var t = await Db.CategoryTypes.FindAsync(id);
        if (t is null) return NotFound();
        t.Type = req.Type;
        t.Description = req.Description;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) =>
        await Db.CategoryTypes.Where(t => t.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
}

public record CategoryTypeRequest([Required, MaxLength(50)] string Type, string? Description);
