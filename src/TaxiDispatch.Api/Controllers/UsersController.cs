using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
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
    [Authorize(Policy = Policies.Supervisor)]
    public async Task<List<UserDto>> GetAll(bool includeDisabled = false)
    {
        var q = Db.Users.AsQueryable();
        if (!includeDisabled) q = q.Where(u => u.DisabledAt == null);
        return await q.OrderBy(u => u.Username).Select(UserDto.Projection).ToListAsync();
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Policies.Supervisor)]
    public async Task<ActionResult<UserDto>> Get(int id) =>
        await Db.Users.Where(u => u.Id == id).Select(UserDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    /// <summary>
    /// Administrators only, except for the very first user (the initial administrator), which needs no login.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest req)
    {
        var actingUserId = ActingUserId;
        if (await Db.Users.AnyAsync())
        {
            if (actingUserId is null) return NoActingUser();
            if (!User.IsInRole(Roles.Administrator)) return Forbid();
        }

        var user = new User
        {
            Username = req.Username,
            FullName = req.FullName,
            RoleId = req.RoleId,
            Extension = CleanExtension(req.Extension),
            Language = Languages.IsSupported(req.Language) ? req.Language! : Languages.Default,
            CreatedById = actingUserId,
            CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = hasher.HashPassword(user, req.Password);
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = user.Id }, (await Get(user.Id)).Value);
    }

    /// <summary>Password is changed only when a new one is sent; the extension only when sent ("" = remove it).</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, UpdateUserRequest req)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var user = await Db.Users.FindAsync(id);
        if (user is null) return NotFound();
        user.Username = req.Username;
        user.FullName = req.FullName;
        user.RoleId = req.RoleId;
        // extension left out = unchanged (older clients / scripts); "" clears it
        if (req.Extension is not null) user.Extension = CleanExtension(req.Extension);
        if (req.Language is not null)
        {
            if (!Languages.IsSupported(req.Language)) return ValidationProblem("Language must be en, sl, de or sr");
            user.Language = req.Language;
        }
        if (!string.IsNullOrEmpty(req.NewPassword))
            user.PasswordHash = hasher.HashPassword(user, req.NewPassword);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Extension as the PBX sends it: trimmed, empty = none.</summary>
    internal static string? CleanExtension(string? ext) => string.IsNullOrWhiteSpace(ext) ? null : ext.Trim();

    [Authorize(Policy = Policies.Admin)]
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

    [Authorize(Policy = Policies.Admin)]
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
}

public record UserDto(int Id, string Username, string FullName, int RoleId, string Role,
    int? CreatedById, DateTime CreatedAt, int? DisabledById, DateTime? DisabledAt, bool IsActive, string? Extension,
    string Language)
{
    public static readonly System.Linq.Expressions.Expression<Func<User, UserDto>> Projection =
        u => new UserDto(u.Id, u.Username, u.FullName, u.RoleId, u.Role.Name,
            u.CreatedById, u.CreatedAt, u.DisabledById, u.DisabledAt, u.DisabledAt == null, u.Extension, u.Language);
}

public record CreateUserRequest(
    [Required, MaxLength(50)] string Username,
    [Required, MaxLength(200)] string FullName,
    [Required, MinLength(8)] string Password,
    [Range(1, int.MaxValue)] int RoleId,
    [MaxLength(20)] string? Extension = null,
    [MaxLength(5)] string? Language = null);

public record UpdateUserRequest(
    [Required, MaxLength(50)] string Username,
    [Required, MaxLength(200)] string FullName,
    [Range(1, int.MaxValue)] int RoleId,
    [MinLength(8)] string? NewPassword,
    [MaxLength(20)] string? Extension = null,
    [MaxLength(5)] string? Language = null);
