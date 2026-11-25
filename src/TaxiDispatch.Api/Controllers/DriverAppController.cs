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
/// API for the driver app (built later; user's choice: our own API). Login with the driver's phone + password (PIN,
/// set in admin Drivers) → JWT with role Driver for Jwt:DriverHours; every other call is for the driver in the token.
/// New messages are also pushed live on /api/hubs/driver (event "message").
/// </summary>
[Route("api/driver")]
[Authorize(Policy = Policies.Driver)]
public class DriverAppController(TaxiDbContext db, IPasswordHasher<Driver> hasher, TokenService tokens,
    PhoneNormalizer phones, DispatchNotifier notifier, ILogger<DriverAppController> log) : ApiControllerBase(db)
{
    private int DriverId => int.Parse(User.FindFirst(Claims.UserId)!.Value);

    /// <summary>
    /// Inactive drivers, unknown phones, drivers without a password and wrong passwords all get the same 401.
    /// 5 wrong passwords in a row lock the driver login for 15 minutes (a new password from admin Drivers unlocks).
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<DriverLoginResponse>> Login(DriverLoginRequest req)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var phone = phones.Normalize(req.Phone);
        var d = phone is null ? null : await Db.Drivers.FirstOrDefaultAsync(x => x.Phone == phone && x.Active);
        if (d?.PasswordHash is null)
        {
            log.LogWarning("Failed driver login for unknown, inactive or password-less phone {Phone} from {Ip}", req.Phone, ip);
            return InvalidLogin();
        }

        var now = DateTime.UtcNow;
        if (d.LockedUntil > now) return Locked(d.LockedUntil.Value - now);

        var result = hasher.VerifyHashedPassword(d, d.PasswordHash, req.Password ?? "");
        if (result == PasswordVerificationResult.Failed)
        {
            var failures = d.FailedLogins + 1;
            var locked = failures >= LoginLockout.MaxFailures;
            d.FailedLogins = locked ? 0 : failures;
            d.LockedUntil = locked ? now + LoginLockout.Duration : null;
            await Db.SaveChangesAsync();
            log.LogWarning("Wrong password for driver {DriverId} from {Ip} ({Failures} in a row){Locked}", d.Id, ip, failures,
                locked ? ", login locked" : "");
            return locked ? Locked(LoginLockout.Duration) : InvalidLogin();
        }

        if (d.FailedLogins != 0 || d.LockedUntil != null || result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            d.FailedLogins = 0;
            d.LockedUntil = null;
            if (result == PasswordVerificationResult.SuccessRehashNeeded) d.PasswordHash = hasher.HashPassword(d, req.Password!);
            await Db.SaveChangesAsync();
        }
        var (token, expiresAt) = tokens.CreateDriverToken(d);
        var me = await Db.Drivers.Where(x => x.Id == d.Id).Select(MessageDriverDto.Projection).SingleAsync();
        return new DriverLoginResponse(token, expiresAt, me);
    }

    /// <summary>The logged-in driver (name, call sign, default car).</summary>
    [HttpGet("me")]
    public Task<MessageDriverDto> Me() =>
        Db.Drivers.Where(d => d.Id == DriverId).Select(MessageDriverDto.Projection).SingleAsync();

    /// <summary>
    /// The driver's messages, oldest first: those after id <paramref name="after"/> (polling), else the newest
    /// <paramref name="limit"/>.
    /// </summary>
    [HttpGet("messages")]
    public async Task<List<DriverMessageDto>> Messages(long? after, int limit = 50)
    {
        limit = Math.Clamp(limit, 1, 200);
        var query = Db.DriverMessages.Where(m => m.DriverId == DriverId);
        if (after is { } a)
            return await query.Where(m => m.Id > a).OrderBy(m => m.Id).Take(limit).Select(DriverMessageDto.Projection).ToListAsync();
        var page = await query.OrderByDescending(m => m.Id).Take(limit).Select(DriverMessageDto.Projection).ToListAsync();
        page.Reverse();
        return page;
    }

    /// <summary>A message from the driver to the call center (optionally about one of the driver's rides).</summary>
    [HttpPost("messages")]
    public async Task<ActionResult<DriverMessageDto>> Send(SendMessageRequest req)
    {
        if (DriverMessageText.Check(req.Text) is { } textError) return Problem(statusCode: 400, title: textError);
        var driverId = DriverId;
        if (req.RideId is { } rideId && !await Db.Rides.AnyAsync(r => r.Id == rideId && r.DriverId == driverId))
            return Problem(statusCode: 400, title: "Ride not found");

        var m = new DriverMessage
        {
            DriverId = driverId, Direction = MessageDirection.FromDriver, Text = req.Text!.Trim(), SentAt = DateTime.UtcNow,
            RideId = req.RideId
        };
        Db.DriverMessages.Add(m);
        await Db.SaveChangesAsync();
        var dto = await Db.DriverMessages.Where(x => x.Id == m.Id).Select(DriverMessageDto.Projection).SingleAsync();
        await notifier.MessagesChanged(driverId, dto);
        return dto;
    }

    /// <summary>Predefined quick replies for the driver (admin System settings → "Predefined messages – driver").</summary>
    [HttpGet("canned")]
    public Task<List<CannedMessageDto>> Canned() => MessagesController.CannedList(Db, CannedAudience.Driver);

    /// <summary>The driver has read the call center's messages up to this id.</summary>
    [HttpPost("messages/read")]
    public async Task<IActionResult> Read(DriverReadRequest req)
    {
        var driverId = DriverId;
        var now = DateTime.UtcNow;
        var changed = await Db.DriverMessages
            .Where(m => m.DriverId == driverId && m.Direction == MessageDirection.ToDriver && m.ReadAt == null && m.Id <= req.UpToId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ReadAt, now));
        if (changed > 0) await notifier.MessagesChanged(driverId, null);
        return NoContent();
    }

    private ObjectResult InvalidLogin() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Wrong phone number or password");

    private ObjectResult Locked(TimeSpan left) =>
        Problem(statusCode: StatusCodes.Status401Unauthorized,
            title: $"Too many wrong passwords. The account is locked for {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min.");
}

public record DriverLoginRequest([Required] string? Phone, [Required] string? Password);
public record DriverLoginResponse(string Token, DateTime ExpiresAt, MessageDriverDto Driver);
public record DriverReadRequest(long UpToId);
