using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

public class ClientsController(TaxiDbContext db) : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<PagedResult<ClientDto>> GetAll(string? search, int? companyId, int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Db.Clients.AsQueryable();
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(c => EF.Functions.ILike(c.Name, $"%{search}%"));
        if (companyId is not null) q = q.Where(c => c.CompanyId == companyId);
        var total = await q.CountAsync();
        var items = await q.OrderBy(c => c.Name).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(ClientDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ClientDto>> Get(int id) =>
        await Db.Clients.Where(c => c.Id == id).Select(ClientDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    [HttpPost]
    public async Task<ActionResult<ClientDto>> Create(ClientRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var c = new Client { CreatedById = userId, CreatedAt = DateTime.UtcNow };
        req.ApplyTo(c);
        Db.Clients.Add(c);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = c.Id }, (await Get(c.Id)).Value);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, ClientRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var c = await Db.Clients.FindAsync(id);
        if (c is null) return NotFound();
        req.ApplyTo(c);
        c.UpdatedById = userId;
        c.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>The client's phone numbers stay, but become unassigned.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        return await Db.Clients.Where(c => c.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
    }
}

public record ClientDto(int Id, string Name, int? CompanyId, string? Company, string? Address, string? Notes,
    bool IsVip, bool IsBlocked, int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt)
{
    public static readonly System.Linq.Expressions.Expression<Func<Client, ClientDto>> Projection =
        c => new ClientDto(c.Id, c.Name, c.CompanyId, c.Company!.ShortName ?? c.Company.Name, c.Address, c.Notes,
            c.IsVip, c.IsBlocked, c.CreatedById, c.CreatedAt, c.UpdatedById, c.UpdatedAt);
}

public record ClientRequest(
    [Required, MaxLength(200)] string Name,
    int? CompanyId,
    [MaxLength(300)] string? Address,
    string? Notes,
    bool IsVip,
    bool IsBlocked)
{
    public void ApplyTo(Client c)
    {
        c.Name = Name;
        c.CompanyId = CompanyId;
        c.Address = Address;
        c.Notes = Notes;
        c.IsVip = IsVip;
        c.IsBlocked = IsBlocked;
    }
}
