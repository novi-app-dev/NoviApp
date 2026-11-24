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

/// <summary>Login: exchange username + password for a JWT, sent afterwards as "Authorization: Bearer &lt;token&gt;".</summary>
public class AuthController(TaxiDbContext db, IPasswordHasher<User> hasher, TokenService tokens) : ApiControllerBase(db)
{
    /// <summary>Disabled users and wrong passwords get 401 (same answer, so usernames can't be probed).</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest req)
    {
        var user = await Db.Users.Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Username == req.Username && u.DisabledAt == null);
        if (user is null) return InvalidLogin();

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password);
        if (result == PasswordVerificationResult.Failed) return InvalidLogin();
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, req.Password);
            await Db.SaveChangesAsync();
        }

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

    private ObjectResult InvalidLogin() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Wrong username or password");
}

public record LoginRequest([Required] string Username, [Required] string Password);

public record LoginResponse(string Token, DateTime ExpiresAt, UserDto User);

public record LanguageRequest([Required] string Language);

public record ChangePasswordRequest([Required] string CurrentPassword, [Required, MinLength(8)] string NewPassword);
