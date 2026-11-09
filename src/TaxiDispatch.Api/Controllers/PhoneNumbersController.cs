using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

[Route("api/phone-numbers")]
public class PhoneNumbersController(TaxiDbContext db, PhoneNormalizer phones, CallerInfoService callers)
    : ApiControllerBase(db)
{
    /// <param name="search">start of the number in any format, e.g. "041 12"</param>
    /// <param name="unassigned">true = only numbers without client and company</param>
    [HttpGet]
    public async Task<PagedResult<PhoneNumberDto>> GetAll(string? search, int? clientId, int? companyId,
        bool? unassigned, int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Db.PhoneNumbers.AsQueryable();
        if (phones.Normalize(search) is { } prefix) q = q.Where(p => p.Phone.StartsWith(prefix));
        if (clientId is not null) q = q.Where(p => p.ClientId == clientId);
        if (companyId is not null) q = q.Where(p => p.CompanyId == companyId);
        if (unassigned == true) q = q.Where(p => p.ClientId == null && p.CompanyId == null);
        var total = await q.CountAsync();
        var items = await q.OrderBy(p => p.Phone).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(PhoneNumberDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PhoneNumberDto>> Get(int id) =>
        await Db.PhoneNumbers.Where(p => p.Id == id).Select(PhoneNumberDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    /// <summary>Who is this number? Accepts any format ("041 123 456", "+386 41 123 456").</summary>
    [HttpGet("lookup/{phone}")]
    public async Task<ActionResult<CallerInfo>> Lookup(string phone)
    {
        var normalized = phones.Normalize(phone);
        if (normalized is null) return NotFound();
        var id = await Db.PhoneNumbers.Where(p => p.Phone == normalized).Select(p => (int?)p.Id).FirstOrDefaultAsync();
        return id is null ? NotFound() : (await callers.GetAsync(id.Value))!;
    }

    /// <summary>Add a number by hand, before it has ever called.</summary>
    [HttpPost]
    public async Task<ActionResult<PhoneNumberDto>> Create(PhoneNumberRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var normalized = phones.Normalize(req.Phone);
        if (normalized is null) return ValidationProblem("Phone has no digits");
        var p = new PhoneNumber { Phone = normalized, CreatedById = userId, CreatedAt = DateTime.UtcNow };
        req.ApplyTo(p);
        Db.PhoneNumbers.Add(p);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = p.Id }, (await Get(p.Id)).Value);
    }

    /// <summary>Assign to a client or company (or neither), change the label. Counters are not editable.</summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, PhoneNumberRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var normalized = phones.Normalize(req.Phone);
        if (normalized is null) return ValidationProblem("Phone has no digits");
        var p = await Db.PhoneNumbers.FindAsync(id);
        if (p is null) return NotFound();
        p.Phone = normalized;
        req.ApplyTo(p);
        p.UpdatedById = userId;
        p.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Also deletes the number's calls from the last month.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        return await Db.PhoneNumbers.Where(p => p.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
    }
}

public record PhoneNumberDto(int Id, string Phone, string? Label,
    int? ClientId, string? Client, int? CompanyId, string? Company,
    int CallCount, int SuccessCount, DateTime? FirstCallAt, DateTime? LastCallAt,
    int? CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt)
{
    public static readonly System.Linq.Expressions.Expression<Func<PhoneNumber, PhoneNumberDto>> Projection =
        p => new PhoneNumberDto(p.Id, p.Phone, p.Label,
            p.ClientId, p.Client!.Name, p.CompanyId, p.Company!.ShortName ?? p.Company.Name,
            p.CallCount, p.SuccessCount, p.FirstCallAt, p.LastCallAt,
            p.CreatedById, p.CreatedAt, p.UpdatedById, p.UpdatedAt);
}

public record PhoneNumberRequest(
    [Required, MaxLength(30)] string Phone,
    int? ClientId,
    int? CompanyId,
    [MaxLength(100)] string? Label) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (ClientId is not null && CompanyId is not null)
            yield return new("A number belongs to a client OR a company, not both", [nameof(ClientId), nameof(CompanyId)]);
    }

    public void ApplyTo(PhoneNumber p)
    {
        p.ClientId = ClientId;
        p.CompanyId = CompanyId;
        p.Label = Label;
    }
}
