using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Driving licences and taxi permits of a driver. Everyone logged in can read; Supervisor/Administrator can change.</summary>
[Route("api/drivers/{driverId:int}/documents")]
public class DriverDocumentsController(TaxiDbContext db) : ApiControllerBase(db)
{
    /// <param name="validOnly">only documents valid today</param>
    [HttpGet]
    public async Task<ActionResult<List<DriverDocumentDto>>> GetAll(int driverId, DriverDocumentType? type, bool validOnly = false)
    {
        if (!await Db.Drivers.AnyAsync(d => d.Id == driverId)) return NotFound();
        var q = Db.DriverDocuments.Where(x => x.DriverId == driverId);
        if (type is not null) q = q.Where(x => x.DocumentType == type);
        if (validOnly)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            q = q.Where(x => x.ValidUntil >= today);
        }
        return await q.OrderBy(x => x.DocumentType).ThenByDescending(x => x.ValidUntil)
            .Select(DriverDocumentDto.Projection).ToListAsync();
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<DriverDocumentDto>> Get(int driverId, int id) =>
        await Db.DriverDocuments.Where(x => x.DriverId == driverId && x.Id == id).Select(DriverDocumentDto.Projection)
            .FirstOrDefaultAsync() is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<DriverDocumentDto>> Create(int driverId, DriverDocumentRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Drivers.AnyAsync(d => d.Id == driverId)) return NotFound();
        var doc = new DriverDocument { DriverId = driverId, CreatedById = userId, CreatedAt = DateTime.UtcNow };
        req.ApplyTo(doc);
        Db.DriverDocuments.Add(doc);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { driverId, id = doc.Id }, (await Get(driverId, doc.Id)).Value);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int driverId, int id, DriverDocumentRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var doc = await Db.DriverDocuments.FirstOrDefaultAsync(x => x.DriverId == driverId && x.Id == id);
        if (doc is null) return NotFound();
        req.ApplyTo(doc);
        doc.UpdatedById = userId;
        doc.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int driverId, int id) =>
        await Db.DriverDocuments.Where(x => x.DriverId == driverId && x.Id == id).ExecuteDeleteAsync() == 0
            ? NotFound() : NoContent();
}

public record DriverDocumentDto(int Id, int DriverId, DriverDocumentType DocumentType, string DocumentNumber,
    string? LicenceCategories, string? IssuedBy, DateOnly? IssuedOn, DateOnly ValidUntil,
    int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt)
{
    public static readonly System.Linq.Expressions.Expression<Func<DriverDocument, DriverDocumentDto>> Projection =
        x => new DriverDocumentDto(x.Id, x.DriverId, x.DocumentType, x.DocumentNumber, x.LicenceCategories,
            x.IssuedBy, x.IssuedOn, x.ValidUntil, x.CreatedById, x.CreatedAt, x.UpdatedById, x.UpdatedAt);
}

public record DriverDocumentRequest(
    DriverDocumentType DocumentType,
    [Required, MaxLength(50)] string DocumentNumber,
    [MaxLength(50)] string? LicenceCategories,
    [MaxLength(100)] string? IssuedBy,
    DateOnly? IssuedOn,
    DateOnly ValidUntil) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (IssuedOn is not null && IssuedOn > ValidUntil)
            yield return new("IssuedOn must not be after ValidUntil", [nameof(IssuedOn)]);
    }

    public void ApplyTo(DriverDocument d)
    {
        d.DocumentType = DocumentType;
        d.DocumentNumber = DocumentNumber.Trim();
        d.LicenceCategories = LicenceCategories;
        d.IssuedBy = IssuedBy;
        d.IssuedOn = IssuedOn;
        d.ValidUntil = ValidUntil;
    }
}
