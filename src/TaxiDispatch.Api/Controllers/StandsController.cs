using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Taxi stands, each with two polygons: the stand location (a car inside is registered to the stand) and the
/// addresses that belong to it. Read = any staff, write = Supervisor.
/// </summary>
public class StandsController(TaxiDbContext db) : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<List<Stand>> GetAll() =>
        await Db.Stands.AsNoTracking().OrderBy(s => s.OrderValue).ThenBy(s => s.Title).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Stand>> Get(int id) =>
        await Db.Stands.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id) is { } s ? s : NotFound();

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<Stand>> Create(StandRequest req)
    {
        var s = new Stand { CreatedById = ActingUserId, CreatedAt = DateTime.UtcNow };
        if (await req.ApplyToAsync(s, Db) is { } e) return Invalid(e);
        Db.Stands.Add(s);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = s.Id }, s);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, StandRequest req)
    {
        var s = await Db.Stands.FindAsync(id);
        if (s is null) return NotFound();
        if (await req.ApplyToAsync(s, Db) is { } e) return Invalid(e);
        s.UpdatedById = ActingUserId;
        s.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Stands that used this one as their backup lose it (FK SET NULL).</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) =>
        await Db.Stands.Where(s => s.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();

    private ActionResult Invalid((string Field, string Message) e)
    {
        ModelState.AddModelError(e.Field, e.Message);
        return ValidationProblem(ModelState);
    }
}

public record StandRequest(
    [Required, MaxLength(100)] string Title,
    int? BackupStandId,
    [Range(0, 1_000_000)] int OrderValue,
    [Required] double[][] LocationPolygon,
    [Required] double[][] AddressPolygon)
{
    public async Task<(string, string)?> ApplyToAsync(Stand s, TaxiDbContext db)
    {
        var (location, e1) = Polygons.Clean(LocationPolygon, "Stand location");
        if (e1 is not null) return ("LocationPolygon", e1);
        var (addresses, e2) = Polygons.Clean(AddressPolygon, "Addresses");
        if (e2 is not null) return ("AddressPolygon", e2);
        if (BackupStandId is { } b)
        {
            if (b == s.Id) return ("BackupStandId", "A stand can't be its own backup.");
            if (!await db.Stands.AnyAsync(x => x.Id == b)) return ("BackupStandId", "Backup stand not found.");
        }

        s.Title = Title.Trim();
        s.BackupStandId = BackupStandId;
        s.OrderValue = OrderValue;
        s.LocationPolygon = location!;
        s.AddressPolygon = addresses!;
        return null;
    }
}
