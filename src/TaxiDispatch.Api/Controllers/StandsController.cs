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

/// <summary>
/// Taxi stands, each with two polygons: the stand location (a car inside is registered to the stand) and the
/// addresses that belong to it. Read = any staff, write = Supervisor.
/// </summary>
public class StandsController(TaxiDbContext db, MapAreas areas) : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<List<Stand>> GetAll() =>
        await Db.Stands.AsNoTracking().OrderBy(s => s.OrderValue).ThenBy(s => s.Title).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Stand>> Get(int id) =>
        await Db.Stands.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id) is { } s ? s : NotFound();

    /// <summary>
    /// Every stand with the free cars waiting at it, first come first. Cars with an assigned / picked-up ride or a
    /// blocked vehicle are left out (as for the nearest free cars); a car whose feed title matches no vehicle is listed
    /// without one.
    /// </summary>
    [HttpGet("queues")]
    public Task<List<StandQueueDto>> Queues([FromServices] StandQueue queue, [FromServices] UnitTracker tracker,
        CancellationToken ct) => QueuesAsync(Db, areas, queue, tracker, ct);

    /// <summary>The stand queues (also for the driver app's "your place at the stand").</summary>
    public static async Task<List<StandQueueDto>> QueuesAsync(TaxiDbContext db, MapAreas areas, StandQueue queue, UnitTracker tracker,
        CancellationToken ct)
        => await ListAsync(db, (await areas.GetAsync(ct)).StandLocations, queue.Current(), tracker, ct);

    /// <summary>Cars queued per area (stands or zones), skipping blocked cars and cars on a ride.</summary>
    public static async Task<List<StandQueueDto>> ListAsync(TaxiDbContext db, IReadOnlyList<MapAreas.Area> stands,
        IReadOnlyList<StandQueue.Entry> entries, UnitTracker tracker, CancellationToken ct)
    {
        var live = tracker.Current.Units.GroupBy(u => u.FeedId).ToDictionary(g => g.Key, g => g.First());
        var units = entries.Select(e => live.GetValueOrDefault(e.FeedId)).OfType<UnitMarker>().ToList();
        var matched = (await UnitMatcher.MatchAsync(db, units, ct))
            .GroupBy(m => m.Unit.FeedId).ToDictionary(g => g.Key, g => g.First());
        var now = DateTime.UtcNow;

        return stands.Select(s => new StandQueueDto(s.Id, s.Title, entries
            .Where(e => e.StandId == s.Id && matched.TryGetValue(e.FeedId, out var m) && m is { VehicleBlocked: false, Ride: null })
            .Select((e, i) =>
            {
                var m = matched[e.FeedId];
                return new QueuedCarDto(i + 1, e.FeedId, m.Unit.Title, e.Since, (int)(now - e.Since).TotalMinutes,
                    m.Vehicle, m.Drivers.FirstOrDefault(d => !d.Blocked)?.Driver);
            }).ToList())).ToList();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<Stand>> Create(StandRequest req)
    {
        var s = new Stand { CreatedById = ActingUserId, CreatedAt = DateTime.UtcNow };
        if (await req.ApplyToAsync(s, Db) is { } e) return Invalid(e);
        Db.Stands.Add(s);
        await Db.SaveChangesAsync();
        areas.Invalidate();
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
        areas.Invalidate();
        return NoContent();
    }

    /// <summary>Stands that used this one as their backup lose it (FK SET NULL).</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await Db.Stands.Where(s => s.Id == id).ExecuteDeleteAsync() == 0) return NotFound();
        areas.Invalidate();
        return NoContent();
    }

    private ActionResult Invalid((string Field, string Message) e)
    {
        ModelState.AddModelError(e.Field, e.Message);
        return ValidationProblem(ModelState);
    }
}

/// <param name="Position">1 = first in line.</param>
public record QueuedCarDto(int Position, int FeedId, string Title, DateTime Since, int WaitingMin, UnitVehicle? Vehicle, UnitDriver? Driver);

public record StandQueueDto(int StandId, string Title, List<QueuedCarDto> Cars);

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
