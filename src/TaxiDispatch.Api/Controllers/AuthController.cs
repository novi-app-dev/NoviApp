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
/// Login: exchange username + password for a short JWT (15 min), sent afterwards as "Authorization: Bearer &lt;token&gt;",
/// plus the HttpOnly refresh cookie that renews it (POST refresh) until 12 h without use or logout.
/// </summary>
public class AuthController(TaxiDbContext db, IPasswordHasher<User> hasher, TokenService tokens, RefreshTokens refresh,
    ILogger<AuthController> log) : ApiControllerBase(db)
{
    /// <summary>
    /// Disabled users and wrong passwords get 401 (same answer, so usernames can't be probed). 5 wrong passwords in a
    /// row lock the account for 15 minutes (401 with the minutes left, also for the right password).
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest req)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var user = await Db.Users.Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Username == req.Username && u.DisabledAt == null);
        if (user is null)
        {
            log.LogWarning("Failed login for unknown or disabled user {Username} from {Ip}", req.Username, ip);
            return InvalidLogin();
        }

        var now = DateTime.UtcNow;
        if (user.LockedUntil > now)
        {
            log.LogWarning("Login attempt on locked user {Username} from {Ip}", user.Username, ip);
            return Locked(user.LockedUntil.Value - now);
        }

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            var failures = user.FailedLogins + 1;
            var locked = failures >= LoginLockout.MaxFailures;
            user.FailedLogins = locked ? 0 : failures;
            user.LockedUntil = locked ? now + LoginLockout.Duration : null;
            await Db.SaveChangesAsync();
            log.LogWarning("Wrong password for {Username} from {Ip} ({Failures} in a row){Locked}", user.Username, ip,
                failures, locked ? ", account locked" : "");
            return locked ? Locked(LoginLockout.Duration) : InvalidLogin();
        }

        user.FailedLogins = 0;
        user.LockedUntil = null;
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = hasher.HashPassword(user, req.Password);
        await Db.SaveChangesAsync();

        await refresh.DeleteExpiredAsync();
        var (refreshToken, refreshExpires) = await refresh.IssueAsync(user.Id);
        RefreshTokens.SetCookie(HttpContext, refreshToken, refreshExpires);
        return await ResponseFor(user);
    }

    /// <summary>
    /// New access token (and a new refresh cookie) from the refresh cookie; 401 when the login has ended (12 h unused,
    /// logout, user disabled, password reset by an admin).
    /// </summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Refresh()
    {
        if (RefreshTokens.FromCookie(HttpContext) is not { } raw) return SessionEnded();
        if (await refresh.RotateAsync(raw) is not { } rotated) return SessionEnded();
        var user = await Db.Users.Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == rotated.UserId && u.DisabledAt == null);
        if (user is null)
        {
            await refresh.RevokeFamilyAsync(rotated.FamilyId);
            return SessionEnded();
        }
        RefreshTokens.SetCookie(HttpContext, rotated.Token, rotated.ExpiresAt);
        return await ResponseFor(user);
    }

    /// <summary>Ends the login of the refresh cookie (the access token still works until it expires, at most 15 min).</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout()
    {
        if (RefreshTokens.FromCookie(HttpContext) is { } raw) await refresh.RevokeAsync(raw);
        RefreshTokens.ClearCookie(HttpContext);
        return NoContent();
    }

    private async Task<LoginResponse> ResponseFor(User user)
    {
        var (token, expiresAt) = tokens.CreateToken(user, user.Role.Name);
        var dto = await Db.Users.Where(u => u.Id == user.Id).Select(UserDto.Projection).SingleAsync();
        return new LoginResponse(token, expiresAt, dto);
    }

    /// <summary>The logged-in user.</summary>
    [HttpGet("me")]
    [Authorize(Policy = Policies.AnyUser)]
    public async Task<ActionResult<UserDto>> Me() =>
        await Db.Users.Where(u => u.Id == ActingUserId).Select(UserDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NoActingUser();

    /// <summary>Changes the logged-in user's own password.</summary>
    [HttpPost("change-password")]
    [Authorize(Policy = Policies.AnyUser)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req)
    {
        var user = await Db.Users.FindAsync(ActingUserId);
        if (user is null) return NoActingUser();
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, req.CurrentPassword) == PasswordVerificationResult.Failed)
            return Problem(statusCode: 400, title: "Current password is wrong");
        user.PasswordHash = hasher.HashPassword(user, req.NewPassword);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>The logged-in user's own screen language (en, sl, de, sr); used from the next request on.</summary>
    [HttpPut("language")]
    [Authorize(Policy = Policies.AnyUser)]
    public async Task<IActionResult> SetLanguage(LanguageRequest req)
    {
        if (!Languages.IsSupported(req.Language)) return ValidationProblem("Language must be en, sl, de or sr");
        if (await Db.Users.Where(u => u.Id == ActingUserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Language, req.Language)) == 0)
            return NoActingUser();
        return NoContent();
    }

    /// <summary>The logged-in user's own colour theme (light, dark, taxi, contrast); null = the installation's default.</summary>
    [HttpPut("theme")]
    [Authorize(Policy = Policies.AnyUser)]
    public async Task<IActionResult> SetTheme(ThemeRequest req)
    {
        if (req.Theme is not null && !Themes.IsSupported(req.Theme)) return ValidationProblem("Theme must be light, dark, taxi or contrast");
        if (await Db.Users.Where(u => u.Id == ActingUserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Theme, req.Theme)) == 0)
            return NoActingUser();
        return NoContent();
    }

    private ObjectResult InvalidLogin() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Wrong username or password");

    private ObjectResult Locked(TimeSpan left) =>
        Problem(statusCode: StatusCodes.Status401Unauthorized,
            title: $"Too many wrong passwords. The account is locked for {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min.");

    private ObjectResult SessionEnded()
    {
        RefreshTokens.ClearCookie(HttpContext);
        return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "The login has ended. Please log in again.");
    }
}

public record LoginRequest([Required] string Username, [Required] string Password);

public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);

public record LanguageRequest([Required] string Language);

/// <summary>Theme null = follow the installation's default.</summary>
public record ThemeRequest(string? Theme);

public record ChangePasswordRequest([Required] string CurrentPassword, [Required, MinLength(8)] string NewPassword);
