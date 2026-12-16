using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Users are disabled, never deleted, so created_by / updated_by on other records stay valid.
/// </summary>
public class UsersController(TaxiDbContext db, IPasswordHasher<User> hasher, RefreshTokens refresh) : ApiControllerBase(db)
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
            CompanyId = req.CompanyId,
            PartnerCanSeeRides = req.PartnerCanSeeRides,
            Extension = CleanExtension(req.Extension),
            Language = Languages.IsSupported(req.Language) ? req.Language! : Languages.Default,
            CreatedById = actingUserId,
            CreatedAt = DateTime.UtcNow
        };
        if (await PartnerProblemAsync(user) is { } bad) return bad;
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
        user.CompanyId = req.CompanyId;
        user.PartnerCanSeeRides = req.PartnerCanSeeRides;
        if (await PartnerProblemAsync(user) is { } bad) return bad;
        // extension left out = unchanged (older clients / scripts); "" clears it
        if (req.Extension is not null) user.Extension = CleanExtension(req.Extension);
        if (req.Language is not null)
        {
            if (!Languages.IsSupported(req.Language)) return ValidationProblem("Language must be en, sl, de or sr");
            user.Language = req.Language;
        }
        var newPassword = !string.IsNullOrEmpty(req.NewPassword);
        if (newPassword)
        {
            user.PasswordHash = hasher.HashPassword(user, req.NewPassword!);
            // a new password from the admin also unlocks the account
            user.FailedLogins = 0;
            user.LockedUntil = null;
        }
        await Db.SaveChangesAsync();
        // a password reset ends the user's logins everywhere (their access token runs out within 15 min)
        if (newPassword) await refresh.RevokeUserAsync(id);
        return NoContent();
    }

    /// <summary>Lifts a login lockout (5 wrong passwords) before its 15 minutes are over.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPost("{id:int}/unlock")]
    public async Task<IActionResult> Unlock(int id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var user = await Db.Users.FindAsync(id);
        if (user is null) return NotFound();
        user.FailedLogins = 0;
        user.LockedUntil = null;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// Partner roles need a company of the matching type (Internal partner = Internal, External partner = External);
    /// staff have none. "May see rides" only applies to internal partners.
    /// </summary>
    private async Task<ObjectResult?> PartnerProblemAsync(User user)
    {
        var role = await Db.Roles.Where(r => r.Id == user.RoleId).Select(r => r.Name).FirstOrDefaultAsync();
        if (role is null) return Problem(statusCode: 400, title: "Role not found");
        if (role != Roles.InternalPartner) user.PartnerCanSeeRides = false;
        if (Roles.PartnerCompanyType(role) is not { } type)
            return user.CompanyId is null ? null : Problem(statusCode: 400, title: "Only partner users have a company");
        if (user.CompanyId is not int companyId) return Problem(statusCode: 400, title: "Partner users need a company");
        var companyType = await Db.Companies.Where(c => c.Id == companyId)
            .Select(c => (CompanyType?)c.CompanyType).FirstOrDefaultAsync();
        if (companyType is null) return Problem(statusCode: 400, title: "Company not found");
        if (companyType != type)
            return Problem(statusCode: 400, title: type == CompanyType.Internal
                ? "An internal partner needs an internal company"
                : "An external partner needs an external company");
        return null;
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
        await refresh.RevokeUserAsync(id);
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
    string Language, int? CompanyId, string? Company, bool PartnerCanSeeRides, DateTime? LockedUntil, string? Theme = null)
{
    public static readonly System.Linq.Expressions.Expression<Func<User, UserDto>> Projection =
        u => new UserDto(u.Id, u.Username, u.FullName, u.RoleId, u.Role.Name,
            u.CreatedById, u.CreatedAt, u.DisabledById, u.DisabledAt, u.DisabledAt == null, u.Extension, u.Language,
            u.CompanyId, u.Company != null ? u.Company.Name : null, u.PartnerCanSeeRides,
            u.LockedUntil > DateTime.UtcNow ? u.LockedUntil : null, u.Theme);
}

public record CreateUserRequest(
    [Required, MaxLength(50)] string Username,
    [Required, MaxLength(200)] string FullName,
    [Required, MinLength(8)] string Password,
    [Range(1, int.MaxValue)] int RoleId,
    [MaxLength(20)] string? Extension = null,
    [MaxLength(5)] string? Language = null,
    int? CompanyId = null,
    bool PartnerCanSeeRides = false);

public record UpdateUserRequest(
    [Required, MaxLength(50)] string Username,
    [Required, MaxLength(200)] string FullName,
    [Range(1, int.MaxValue)] int RoleId,
    [MinLength(8)] string? NewPassword,
    [MaxLength(20)] string? Extension = null,
    [MaxLength(5)] string? Language = null,
    int? CompanyId = null,
    bool PartnerCanSeeRides = false);
