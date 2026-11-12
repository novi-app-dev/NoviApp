using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

public class RolesController(TaxiDbContext db) : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<List<RoleDto>> GetAll() =>
        await Db.Roles.OrderBy(r => r.Id).Select(r => new RoleDto(r.Id, r.Name, r.Description)).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<RoleDto>> Get(int id) =>
        await Db.Roles.Where(r => r.Id == id).Select(r => new RoleDto(r.Id, r.Name, r.Description)).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Admin)]
    [HttpPost]
    public async Task<ActionResult<RoleDto>> Create(RoleRequest req)
    {
        var role = new Role { Name = req.Role, Description = req.Description };
        Db.Roles.Add(role);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = role.Id }, new RoleDto(role.Id, role.Name, role.Description));
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, RoleRequest req)
    {
        var role = await Db.Roles.FindAsync(id);
        if (role is null) return NotFound();
        role.Name = req.Role;
        role.Description = req.Description;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) =>
        await Db.Roles.Where(r => r.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
}

public record RoleDto(int Id, string Role, string? Description);

public record RoleRequest([Required, MaxLength(50)] string Role, string? Description);
