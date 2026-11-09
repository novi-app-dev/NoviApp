using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Users are disabled, never deleted, so created_by / updated_by on other records stay valid.
/// </summary>
public class UsersController(TaxiDbContext db, IPasswordHasher<User> hasher) : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<List<UserDto>> GetAll(bool includeDisabled = false)
    {
        var q = Db.Users.AsQueryable();
        if (!includeDisabled) q = q.Where(u => u.DisabledAt == null);
        return await q.OrderBy(u => u.Username).Select(UserDto.Projection).ToListAsync();
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<UserDto>> Get(int id) =>
        await Db.Users.Where(u => u.Id == id).Select(UserDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    /// <summary>
    /// Needs the X-User-Id header, except for the very first user (the initial administrator).
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest req)
    {
        var actingUserId = await ActingUserIdAsync();
        if (actingUserId is null && await Db.Users.AnyAsync()) return NoActingUser();

        var user = new User
        {
            Username = req.Username,
            FullName = req.FullName,
            RoleId = req.RoleId,
            CreatedById = actingUserId,
            CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = hasher.HashPassword(user, req.Password);
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = user.Id }, (await Get(user.Id)).Value);
    }

    /// <summary>Password is changed only when a new one is sent.</summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, UpdateUserRequest req)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var user = await Db.Users.FindAsync(id);
        if (user is null) return NotFound();
        user.Username = req.Username;
        user.FullName = req.FullName;
        user.RoleId = req.RoleId;
        if (!string.IsNullOrEmpty(req.NewPassword))
            user.PasswordHash = hasher.HashPassword(user, req.NewPassword);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:int}/disable")]
    public async Task<IActionResult> Disable(int id)
    {
        if (await ActingUserIdAsync() is not int actingUserId) return NoActingUser();
        if (actingUserId == id) return Problem(statusCode: 400, title: "You can't disable yourself");
        var user = await Db.Users.FindAsync(id);
        if (user is null) return NotFound();
        if (user.DisabledAt is null)
        {
            user.DisabledById = actingUserId;
            user.DisabledAt = DateTime.UtcNow;
            await Db.SaveChangesAsync();
        }
        return NoContent();
    }

    [HttpPost("{id:int}/enable")]
    public async Task<IActionResult> Enable(int id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var user = await Db.Users.FindAsync(id);
        if (user is null) return NotFound();
        user.DisabledById = null;
        user.DisabledAt = null;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Checks a username and password. Disabled users are rejected.</summary>
    [HttpPost("verify-password")]
    public async Task<ActionResult<UserDto>> VerifyPassword(VerifyPasswordRequest req)
    {
        var user = await Db.Users.FirstOrDefaultAsync(u => u.Username == req.Username && u.DisabledAt == null);
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
            return Unauthorized();
        return (await Get(user.Id)).Value!;
    }
}

public record UserDto(int Id, string Username, string FullName, int RoleId, string Role,
    int? CreatedById, DateTime CreatedAt, int? DisabledById, DateTime? DisabledAt, bool IsActive)
{
    public static readonly System.Linq.Expressions.Expression<Func<User, UserDto>> Projection =
        u => new UserDto(u.Id, u.Username, u.FullName, u.RoleId, u.Role.Name,
            u.CreatedById, u.CreatedAt, u.DisabledById, u.DisabledAt, u.DisabledAt == null);
}

public record CreateUserRequest(
    [Required, MaxLength(50)] string Username,
    [Required, MaxLength(200)] string FullName,
    [Required, MinLength(8)] string Password,
    [Range(1, int.MaxValue)] int RoleId);

public record UpdateUserRequest(
    [Required, MaxLength(50)] string Username,
    [Required, MaxLength(200)] string FullName,
    [Range(1, int.MaxValue)] int RoleId,
    [MinLength(8)] string? NewPassword);

public record VerifyPasswordRequest([Required] string Username, [Required] string Password);
