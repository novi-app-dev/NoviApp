using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Driver and vehicle categories ('Speaks German', 'Station wagon'...).</summary>
public class CategoriesController(TaxiDbContext db) : ApiControllerBase(db)
{
    /// <param name="typeId">1 = Driver, 2 = Vehicle; omit for all</param>
    [HttpGet]
    public async Task<List<CategoryDto>> GetAll(int? typeId)
    {
        var q = Db.Categories.AsQueryable();
        if (typeId is not null) q = q.Where(c => c.TypeId == typeId);
        return await q.OrderBy(c => c.TypeId).ThenBy(c => c.Name).Select(CategoryDto.Projection).ToListAsync();
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CategoryDto>> Get(int id) =>
        await Db.Categories.Where(c => c.Id == id).Select(CategoryDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Admin)]
    [HttpPost]
    public async Task<ActionResult<CategoryDto>> Create(CategoryRequest req)
    {
        var c = new Category { TypeId = req.TypeId, Name = req.Name, Description = req.Description };
        Db.Categories.Add(c);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = c.Id }, (await Get(c.Id)).Value);
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, CategoryRequest req)
    {
        var c = await Db.Categories.FindAsync(id);
        if (c is null) return NotFound();
        c.TypeId = req.TypeId;
        c.Name = req.Name;
        c.Description = req.Description;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) =>
        await Db.Categories.Where(c => c.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
}

public record CategoryDto(int Id, int TypeId, string Type, string Name, string? Description)
{
    public static readonly System.Linq.Expressions.Expression<Func<Category, CategoryDto>> Projection =
        c => new CategoryDto(c.Id, c.TypeId, c.Type.Type, c.Name, c.Description);
}

public record CategoryRequest([Range(1, int.MaxValue)] int TypeId, [Required, MaxLength(100)] string Name, string? Description);
