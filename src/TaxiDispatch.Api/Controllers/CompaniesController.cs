using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

public class CompaniesController(TaxiDbContext db, PhoneNormalizer phones) : ApiControllerBase(db)
{
    /// <param name="search">part of the name, short name or tax id</param>
    [HttpGet]
    public async Task<PagedResult<CompanyDto>> GetAll(string? search, int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Db.Companies.AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(c => EF.Functions.ILike(c.Name, $"%{search}%") || EF.Functions.ILike(c.ShortName!, $"%{search}%")
                || EF.Functions.ILike(c.TaxId!, $"%{search}%"));
        var total = await q.CountAsync();
        var items = await q.OrderBy(c => c.Name).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(CompanyDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CompanyDto>> Get(int id) =>
        await Db.Companies.Where(c => c.Id == id).Select(CompanyDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<CompanyDto>> Create(CompanyRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var c = new Company { CreatedById = userId, CreatedAt = DateTime.UtcNow };
        req.ApplyTo(c, phones);
        Db.Companies.Add(c);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = c.Id }, (await Get(c.Id)).Value);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, CompanyRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var c = await Db.Companies.FindAsync(id);
        if (c is null) return NotFound();
        req.ApplyTo(c, phones);
        c.UpdatedById = userId;
        c.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Fails with 409 while clients still belong to the company. Its phone numbers become unassigned.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        return await Db.Companies.Where(c => c.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
    }

    // ---- driver / vehicle categories the company requires ----

    [HttpGet("{id:int}/categories")]
    public async Task<ActionResult<List<CategoryDto>>> GetCategories(int id)
    {
        if (!await Db.Companies.AnyAsync(c => c.Id == id)) return NotFound();
        return await Db.CompanyCategories.Where(cc => cc.CompanyId == id)
            .Select(cc => cc.Category).OrderBy(c => c.TypeId).ThenBy(c => c.Name)
            .Select(CategoryDto.Projection).ToListAsync();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:int}/categories/{categoryId:int}")]
    public async Task<IActionResult> AddCategory(int id, int categoryId)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Companies.AnyAsync(c => c.Id == id)) return NotFound();
        if (await Db.CompanyCategories.AnyAsync(cc => cc.CompanyId == id && cc.CategoryId == categoryId))
            return NoContent();
        Db.CompanyCategories.Add(new CompanyCategory
        {
            CompanyId = id, CategoryId = categoryId, CreatedById = userId, CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Replaces the whole list with the given category ids.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}/categories")]
    public async Task<IActionResult> SetCategories(int id, List<int> categoryIds)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Companies.AnyAsync(c => c.Id == id)) return NotFound();

        var wanted = categoryIds.Distinct().ToHashSet();
        var current = await Db.CompanyCategories.Where(cc => cc.CompanyId == id).ToListAsync();
        Db.CompanyCategories.RemoveRange(current.Where(cc => !wanted.Contains(cc.CategoryId)));
        var existing = current.Select(cc => cc.CategoryId).ToHashSet();
        foreach (var categoryId in wanted.Where(cid => !existing.Contains(cid)))
            Db.CompanyCategories.Add(new CompanyCategory
            {
                CompanyId = id, CategoryId = categoryId, CreatedById = userId, CreatedAt = DateTime.UtcNow
            });
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}/categories/{categoryId:int}")]
    public async Task<IActionResult> RemoveCategory(int id, int categoryId)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        return await Db.CompanyCategories.Where(cc => cc.CompanyId == id && cc.CategoryId == categoryId)
            .ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
    }
}

public record CompanyDto(
    int Id, string Name, string? ShortName, string? Category, CompanyType CompanyType,
    string? Phone, string? Email, string? Address,
    bool DelayedPayment, int? DefaultPaymentTypeId, string? DefaultPaymentType,
    int? DefaultTariffId, string? DefaultTariff, decimal? DiscountPercent,
    bool SignatureRequired, bool TaxableEntity, decimal? DefaultTaxRate, string? Notes,
    int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt,
    string? TaxId, string? PostCode)
{
    public static readonly System.Linq.Expressions.Expression<Func<Company, CompanyDto>> Projection =
        c => new CompanyDto(c.Id, c.Name, c.ShortName, c.Category, c.CompanyType,
            c.Phone, c.Email, c.Address,
            c.DelayedPayment, c.DefaultPaymentTypeId, c.DefaultPaymentType!.Name,
            c.DefaultTariffId, c.DefaultTariff!.Name, c.DiscountPercent,
            c.SignatureRequired, c.TaxableEntity, c.DefaultTaxRate, c.Notes,
            c.CreatedById, c.CreatedAt, c.UpdatedById, c.UpdatedAt,
            c.TaxId, c.PostCode);
}

public record CompanyRequest(
    [Required, MaxLength(200)] string Name,
    [MaxLength(50)] string? ShortName,
    [MaxLength(50)] string? Category,
    CompanyType CompanyType,
    [MaxLength(30)] string? Phone,
    [MaxLength(200), EmailAddress] string? Email,
    [MaxLength(300)] string? Address,
    bool DelayedPayment,
    int? DefaultPaymentTypeId,
    int? DefaultTariffId,
    [Range(0, 100)] decimal? DiscountPercent,
    bool SignatureRequired,
    bool TaxableEntity,
    [Range(0, 100)] decimal? DefaultTaxRate,
    string? Notes,
    [MaxLength(20)] string? TaxId = null,
    [MaxLength(10)] string? PostCode = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (TaxableEntity && DefaultTaxRate is null)
            yield return new("DefaultTaxRate is required when TaxableEntity is true", [nameof(DefaultTaxRate)]);
    }

    public void ApplyTo(Company c, PhoneNormalizer phones)
    {
        c.Name = Name;
        c.ShortName = ShortName;
        c.Category = Category;
        c.CompanyType = CompanyType;
        c.Phone = phones.Normalize(Phone);
        c.Email = Email;
        c.Address = Address;
        c.DelayedPayment = DelayedPayment;
        c.DefaultPaymentTypeId = DefaultPaymentTypeId;
        c.DefaultTariffId = DefaultTariffId;
        c.DiscountPercent = DiscountPercent;
        c.SignatureRequired = SignatureRequired;
        c.TaxableEntity = TaxableEntity;
        c.DefaultTaxRate = DefaultTaxRate;
        c.Notes = Notes;
        c.TaxId = string.IsNullOrWhiteSpace(TaxId) ? null : TaxId.Trim();
        c.PostCode = string.IsNullOrWhiteSpace(PostCode) ? null : PostCode.Trim();
    }
}
