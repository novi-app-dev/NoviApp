using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Ride status names and colours (ride_statuses). The rows are fixed (the rides' statuses map to them); Administrators
/// can rename them and change the colours. Read: any staff.
/// </summary>
[Route("api/ride-statuses")]
public class RideStatusesController(TaxiDbContext db) : ApiControllerBase(db)
{
    [HttpGet]
    [Authorize(Policy = Policies.AnyUser)]
    public async Task<List<RideStatusDto>> GetAll() =>
        await Db.RideStatuses.OrderBy(s => s.Id).Select(s => new RideStatusDto(s.Id, s.Name, s.Color)).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<RideStatusDto>> Get(short id) =>
        await Db.RideStatuses.Where(s => s.Id == id).Select(s => new RideStatusDto(s.Id, s.Name, s.Color)).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(short id, RideStatusRequest req)
    {
        var s = await Db.RideStatuses.FindAsync(id);
        if (s is null) return NotFound();
        s.Name = req.Name.Trim();
        s.Color = req.Color.TrimStart('#').ToUpperInvariant();
        await Db.SaveChangesAsync();
        return NoContent();
    }
}

/// <param name="Color">Hex RGB without '#', e.g. "D8BFD8".</param>
public record RideStatusDto(short Id, string Name, string Color);

public record RideStatusRequest(
    [Required, MaxLength(50)] string Name,
    [Required, RegularExpression("^#?[0-9A-Fa-f]{6}$", ErrorMessage = "Colour must be 6 hex digits, e.g. D8BFD8")] string Color);
