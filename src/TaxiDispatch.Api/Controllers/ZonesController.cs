using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Dispatch zones drawn on the map. Read = any staff, write = Supervisor.</summary>
public class ZonesController(TaxiDbContext db, MapAreas areas) : ApiControllerBase(db)
{
    /// <summary>All zones with their polygons (a few dozen, small enough to send at once), in list order.</summary>
    [HttpGet]
    public async Task<List<Zone>> GetAll() =>
        await Db.Zones.AsNoTracking().OrderBy(z => z.OrderValue).ThenBy(z => z.Title).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Zone>> Get(int id) =>
        await Db.Zones.AsNoTracking().FirstOrDefaultAsync(z => z.Id == id) is { } z ? z : NotFound();

    /// <summary>
    /// Every zone with the free cars inside it in arrival order (<see cref="ZoneQueue"/>; call center zones strip), same
    /// rules as the stand queues.
    /// </summary>
    [HttpGet("queues")]
    public async Task<List<StandQueueDto>> Queues([FromServices] ZoneQueue queue, [FromServices] UnitTracker tracker,
        CancellationToken ct)
        => await StandsController.ListAsync(Db, (await areas.GetAsync(ct)).Zones, queue.Current(), tracker, ct);

    /// <summary>Which zone and which stand (by its address polygon) a point lies in; null when none.</summary>
    [HttpGet("locate")]
    public async Task<LocateResult> Locate([FromQuery, Range(-90, 90)] double lat, [FromQuery, Range(-180, 180)] double lon,
        CancellationToken ct)
    {
        var (zone, stand) = await areas.LocateAsync(lat, lon, ct);
        return new LocateResult(zone?.Id, zone?.Title, stand?.Id, stand?.Title);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<Zone>> Create(ZoneRequest req)
    {
        var z = new Zone { CreatedById = ActingUserId, CreatedAt = DateTime.UtcNow };
        if (await req.ApplyToAsync(z, Db) is { } error) return Invalid(error);
        Db.Zones.Add(z);
        await Db.SaveChangesAsync();
        areas.Invalidate();
        return CreatedAtAction(nameof(Get), new { id = z.Id }, z);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, ZoneRequest req)
    {
        var z = await Db.Zones.FindAsync(id);
        if (z is null) return NotFound();
        if (await req.ApplyToAsync(z, Db) is { } error) return Invalid(error);
        z.UpdatedById = ActingUserId;
        z.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        areas.Invalidate();
        return NoContent();
    }

    /// <summary>Other zones that used this one as a backup lose it (FK SET NULL).</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await Db.Zones.Where(z => z.Id == id).ExecuteDeleteAsync() == 0) return NotFound();
        areas.Invalidate();
        return NoContent();
    }

    private ActionResult Invalid((string Field, string Message) e)
    {
        ModelState.AddModelError(e.Field, e.Message);
        return ValidationProblem(ModelState);
    }
}

public record LocateResult(int? ZoneId, string? Zone, int? StandId, string? Stand);

public record ZoneRequest(
    [Required, MaxLength(100)] string Title,
    [Range(0, 1_000_000)] int? AutodispatchDistanceLimit,
    [Range(0, 1440)] int? DriverPickupMaximumMinutes,
    int?[]? BackupZoneIds,
    [Range(0, 1_000_000)] int OrderValue,
    [Required] double[][] Polygon)
{
    /// <summary>Copies the request onto the zone; returns (field, message) when something is wrong.</summary>
    public async Task<(string, string)?> ApplyToAsync(Zone z, TaxiDbContext db)
    {
        var (polygon, error) = Polygons.Clean(Polygon, "Polygon");
        if (error is not null) return ("Polygon", error);

        // backups: up to 5, in order, no repeats, not the zone itself, all existing
        var backups = (BackupZoneIds ?? []).Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        if (backups.Count > 5) return ("BackupZoneIds", "At most 5 backup zones.");
        if (z.Id != 0 && backups.Contains(z.Id)) return ("BackupZoneIds", "A zone can't be its own backup.");
        if (backups.Count > 0 && await db.Zones.CountAsync(x => backups.Contains(x.Id)) != backups.Count)
            return ("BackupZoneIds", "Backup zone not found.");

        z.Title = Title.Trim();
        z.AutodispatchDistanceLimit = AutodispatchDistanceLimit;
        z.DriverPickupMaximumMinutes = DriverPickupMaximumMinutes;
        int? At(int i) => i < backups.Count ? backups[i] : null;
        z.BackupZone1Id = At(0);
        z.BackupZone2Id = At(1);
        z.BackupZone3Id = At(2);
        z.BackupZone4Id = At(3);
        z.BackupZone5Id = At(4);
        z.OrderValue = OrderValue;
        z.Polygon = polygon!;
        (z.LatCenter, z.LonCenter) = Polygons.Center(polygon!);
        return null;
    }
}
