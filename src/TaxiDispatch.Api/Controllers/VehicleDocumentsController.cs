using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Registration certificate, insurance, technical inspection and taxi licence of a vehicle.
/// Everyone logged in can read; Supervisor/Administrator can change.
/// </summary>
[Route("api/vehicles/{vehicleId:int}/documents")]
public class VehicleDocumentsController(TaxiDbContext db) : ApiControllerBase(db)
{
    /// <param name="validOnly">only documents valid today</param>
    [HttpGet]
    public async Task<ActionResult<List<VehicleDocumentDto>>> GetAll(int vehicleId, VehicleDocumentType? type, bool validOnly = false)
    {
        if (!await Db.Vehicles.AnyAsync(v => v.Id == vehicleId)) return NotFound();
        var q = Db.VehicleDocuments.Where(x => x.VehicleId == vehicleId);
        if (type is not null) q = q.Where(x => x.DocumentType == type);
        if (validOnly)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            q = q.Where(x => x.ValidUntil >= today);
        }
        return await q.OrderBy(x => x.DocumentType).ThenByDescending(x => x.ValidUntil)
            .Select(VehicleDocumentDto.Projection).ToListAsync();
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<VehicleDocumentDto>> Get(int vehicleId, int id) =>
        await Db.VehicleDocuments.Where(x => x.VehicleId == vehicleId && x.Id == id).Select(VehicleDocumentDto.Projection)
            .FirstOrDefaultAsync() is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<VehicleDocumentDto>> Create(int vehicleId, VehicleDocumentRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Vehicles.AnyAsync(v => v.Id == vehicleId)) return NotFound();
        var doc = new VehicleDocument { VehicleId = vehicleId, CreatedById = userId, CreatedAt = DateTime.UtcNow };
        req.ApplyTo(doc);
        Db.VehicleDocuments.Add(doc);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { vehicleId, id = doc.Id }, (await Get(vehicleId, doc.Id)).Value);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int vehicleId, int id, VehicleDocumentRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var doc = await Db.VehicleDocuments.FirstOrDefaultAsync(x => x.VehicleId == vehicleId && x.Id == id);
        if (doc is null) return NotFound();
        req.ApplyTo(doc);
        doc.UpdatedById = userId;
        doc.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int vehicleId, int id) =>
        await Db.VehicleDocuments.Where(x => x.VehicleId == vehicleId && x.Id == id).ExecuteDeleteAsync() == 0
            ? NotFound() : NoContent();
}

public record VehicleDocumentDto(int Id, int VehicleId, VehicleDocumentType DocumentType, string DocumentNumber,
    string? IssuedBy, DateOnly? IssuedOn, DateOnly ValidUntil,
    int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt)
{
    public static readonly System.Linq.Expressions.Expression<Func<VehicleDocument, VehicleDocumentDto>> Projection =
        x => new VehicleDocumentDto(x.Id, x.VehicleId, x.DocumentType, x.DocumentNumber,
            x.IssuedBy, x.IssuedOn, x.ValidUntil, x.CreatedById, x.CreatedAt, x.UpdatedById, x.UpdatedAt);
}

public record VehicleDocumentRequest(
    VehicleDocumentType DocumentType,
    [Required, MaxLength(50)] string DocumentNumber,
    [MaxLength(100)] string? IssuedBy,
    DateOnly? IssuedOn,
    DateOnly ValidUntil) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (IssuedOn is not null && IssuedOn > ValidUntil)
            yield return new("IssuedOn must not be after ValidUntil", [nameof(IssuedOn)]);
    }

    public void ApplyTo(VehicleDocument d)
    {
        d.DocumentType = DocumentType;
        d.DocumentNumber = DocumentNumber.Trim();
        d.IssuedBy = IssuedBy;
        d.IssuedOn = IssuedOn;
        d.ValidUntil = ValidUntil;
    }
}
