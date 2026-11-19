using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Points of interest / saved places for the address suggestions. Read = any staff, write = Supervisor.</summary>
public class PoisController(TaxiDbContext db) : ApiControllerBase(db)
{
    /// <param name="search">every word must be in the title</param>
    [HttpGet]
    public async Task<PagedResult<PoiDto>> GetAll(string? search, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Search(Db.Pois.AsNoTracking(), search);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(p => p.Title).ThenBy(p => p.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(PoiDto.Projection).ToListAsync(ct);
        return new(items, total, page, pageSize);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PoiDto>> Get(int id) =>
        await Db.Pois.Where(p => p.Id == id).Select(PoiDto.Projection).FirstOrDefaultAsync() is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<PoiDto>> Create(PoiRequest req)
    {
        var p = new Poi { CreatedById = ActingUserId, CreatedAt = DateTime.UtcNow };
        req.ApplyTo(p);
        Db.Pois.Add(p);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = p.Id }, (await Get(p.Id)).Value);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, PoiRequest req)
    {
        var p = await Db.Pois.FindAsync(id);
        if (p is null) return NotFound();
        req.ApplyTo(p);
        p.UpdatedById = ActingUserId;
        p.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) =>
        await Db.Pois.Where(p => p.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();

    /// <summary>Every word of the text somewhere in the title (case-insensitive).</summary>
    public static IQueryable<Poi> Search(IQueryable<Poi> q, string? text)
    {
        foreach (var word in (text ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Take(8))
        {
            var like = SearchText.Like(word);
            q = q.Where(p => EF.Functions.ILike(p.Title, like, "\\"));
        }
        return q;
    }
}

public record PoiDto(int Id, string Title, double Lat, double Lng)
{
    public static readonly System.Linq.Expressions.Expression<Func<Poi, PoiDto>> Projection = p => new PoiDto(p.Id, p.Title, p.Lat, p.Lng);
}

public record PoiRequest(
    [Required, MaxLength(200)] string Title,
    [Range(-90, 90)] double Lat,
    [Range(-180, 180)] double Lng)
{
    public void ApplyTo(Poi p)
    {
        p.Title = Title.Trim();
        p.Lat = Math.Round(Lat, 7);
        p.Lng = Math.Round(Lng, 7);
    }
}
