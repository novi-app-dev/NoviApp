using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Vehicles are deactivated, never deleted. Everyone logged in can read; Supervisor/Administrator can change.
/// Documents: /api/vehicles/{id}/documents.
/// </summary>
public class VehiclesController(TaxiDbContext db) : ApiControllerBase(db)
{
    /// <param name="search">part of registration, make or model, or the exact vehicle number</param>
    /// <param name="categoryId">only vehicles with this category</param>
    /// <param name="minSeats">at least this many passenger seats</param>
    [HttpGet]
    public async Task<PagedResult<VehicleDto>> GetAll(string? search, int? companyId, int? categoryId, int? minSeats,
        bool includeInactive = false, int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Db.Vehicles.AsQueryable();
        if (!includeInactive) q = q.Where(v => v.Active);
        if (!string.IsNullOrWhiteSpace(search))
        {
            // every word must match the plate, the car number, the make or the model ("VW ID4" = make VW + model ID4)
            var whole = Registration.Normalize(search);
            var exact = search.Trim();
            var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var byWords = q;
            foreach (var word in words)
            {
                var reg = Registration.Normalize(word);
                var like = SearchText.Like(word);
                byWords = byWords.Where(v => (reg != "" && v.Registration.Contains(reg)) || v.VehicleNumber == word
                    || EF.Functions.ILike(v.Make, like, "\\") || EF.Functions.ILike(v.Model, like, "\\"));
            }
            // a plate typed with spaces ("LJ 01 NVI") still matches as one
            q = whole == "" ? byWords : byWords.Union(q.Where(v => v.Registration.Contains(whole) || v.VehicleNumber == exact));
        }
        if (companyId is not null) q = q.Where(v => v.CompanyId == companyId);
        if (categoryId is not null) q = q.Where(v => v.Categories.Any(c => c.CategoryId == categoryId));
        if (minSeats is not null) q = q.Where(v => v.Seats >= minSeats);
        var total = await q.CountAsync();
        var items = await q.OrderBy(v => v.Registration).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(VehicleDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<VehicleDto>> Get(int id) =>
        await Db.Vehicles.Where(v => v.Id == id).Select(VehicleDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<VehicleDto>> Create(VehicleRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var v = new Vehicle { CreatedById = userId, CreatedAt = DateTime.UtcNow };
        req.ApplyTo(v);
        Db.Vehicles.Add(v);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = v.Id }, (await Get(v.Id)).Value);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, VehicleRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var v = await Db.Vehicles.FindAsync(id);
        if (v is null) return NotFound();
        req.ApplyTo(v);
        v.UpdatedById = userId;
        v.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Also removes it as default vehicle from its drivers.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:int}/deactivate")]
    public async Task<IActionResult> Deactivate(int id)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var v = await Db.Vehicles.FindAsync(id);
        if (v is null) return NotFound();
        if (v.Active)
        {
            await using var tx = await Db.Database.BeginTransactionAsync();
            v.Active = false;
            v.DeactivatedById = userId;
            v.DeactivatedAt = DateTime.UtcNow;
            await Db.SaveChangesAsync();
            // reference cleanup, not a manual edit of the driver, so updated_by/at stay untouched
            await Db.Drivers.Where(d => d.DefaultVehicleId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.DefaultVehicleId, (int?)null));
            await tx.CommitAsync();
        }
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:int}/activate")]
    public async Task<IActionResult> Activate(int id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var v = await Db.Vehicles.FindAsync(id);
        if (v is null) return NotFound();
        v.Active = true;
        v.DeactivatedById = null;
        v.DeactivatedAt = null;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    // ---- vehicle categories (only categories of type Vehicle) ----

    [HttpGet("{id:int}/categories")]
    public async Task<ActionResult<List<CategoryDto>>> GetCategories(int id)
    {
        if (!await Db.Vehicles.AnyAsync(v => v.Id == id)) return NotFound();
        return await Db.VehicleCategories.Where(vc => vc.VehicleId == id)
            .Select(vc => vc.Category).OrderBy(c => c.Name)
            .Select(CategoryDto.Projection).ToListAsync();
    }

    /// <summary>Replaces the vehicle's categories with the given ids.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}/categories")]
    public async Task<IActionResult> SetCategories(int id, List<int> categoryIds)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Vehicles.AnyAsync(v => v.Id == id)) return NotFound();

        var wanted = categoryIds.Distinct().ToHashSet();
        var valid = await Db.Categories.CountAsync(c => wanted.Contains(c.Id) && c.TypeId == CategoryType.Vehicle);
        if (valid != wanted.Count)
            return Problem(statusCode: 400, title: "Only existing categories of type Vehicle can be assigned to a vehicle");

        var current = await Db.VehicleCategories.Where(vc => vc.VehicleId == id).ToListAsync();
        Db.VehicleCategories.RemoveRange(current.Where(vc => !wanted.Contains(vc.CategoryId)));
        var existing = current.Select(vc => vc.CategoryId).ToHashSet();
        foreach (var categoryId in wanted.Where(cid => !existing.Contains(cid)))
            Db.VehicleCategories.Add(new VehicleCategory
            {
                VehicleId = id, CategoryId = categoryId, CreatedById = userId, CreatedAt = DateTime.UtcNow
            });
        await Db.SaveChangesAsync();
        return NoContent();
    }
}

/// <summary>Registration plates are stored upper case without spaces or dashes: "lj ab-123" → "LJAB123".</summary>
public static class Registration
{
    public static string Normalize(string input) =>
        new(input.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}

public record VehicleDto(
    int Id, string Registration, string? VehicleNumber, string Make, string Model, string? Color, short? Year,
    short Seats, string? Vin, int? CompanyId, string? Company, bool Blocked, string? Note,
    bool Active, int? DeactivatedById, DateTime? DeactivatedAt,
    int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt)
{
    public static readonly System.Linq.Expressions.Expression<Func<Vehicle, VehicleDto>> Projection =
        v => new VehicleDto(v.Id, v.Registration, v.VehicleNumber, v.Make, v.Model, v.Color, v.Year,
            v.Seats, v.Vin, v.CompanyId, v.Company!.Name, v.Blocked, v.Note,
            v.Active, v.DeactivatedById, v.DeactivatedAt,
            v.CreatedById, v.CreatedAt, v.UpdatedById, v.UpdatedAt);
}

public record VehicleRequest(
    [Required, MaxLength(30)] string Registration,
    [MaxLength(20)] string? VehicleNumber,
    [Required, MaxLength(50)] string Make,
    [Required, MaxLength(50)] string Model,
    [MaxLength(30)] string? Color,
    [Range(1950, 2100)] short? Year,
    [Range(1, 20)] short Seats,
    [RegularExpression(@"^\s*[A-HJ-NPR-Za-hj-npr-z0-9]{17}\s*$", ErrorMessage = "VIN must be 17 letters/digits (no I, O, Q)")] string? Vin,
    int? CompanyId,
    bool Blocked,
    string? Note) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        var reg = Controllers.Registration.Normalize(Registration);
        if (reg.Length is < 2 or > 20)
            yield return new("Registration must have 2 to 20 letters/digits", [nameof(Registration)]);
    }

    public void ApplyTo(Vehicle v)
    {
        v.Registration = Controllers.Registration.Normalize(Registration);
        v.VehicleNumber = string.IsNullOrWhiteSpace(VehicleNumber) ? null : VehicleNumber.Trim();
        v.Make = Make.Trim();
        v.Model = Model.Trim();
        v.Color = Color;
        v.Year = Year;
        v.Seats = Seats;
        v.Vin = string.IsNullOrWhiteSpace(Vin) ? null : Vin.Trim().ToUpperInvariant();
        v.CompanyId = CompanyId;
        v.Blocked = Blocked;
        v.Note = Note;
    }
}
