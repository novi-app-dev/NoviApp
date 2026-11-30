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
    PhoneNormalizer phones, DispatchNotifier notifier, ShiftService shifts, RideOfferService offers,
    ILogger<DriverAppController> log) : ApiControllerBase(db)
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

    /// <summary>The driver's running shift (car, start, pause); 204 when he is not logged in to a car.</summary>
    [HttpGet("shift")]
    public async Task<ActionResult<DriverShiftDto>> Shift() =>
        await shifts.RunningAsync(DriverId) is { } s ? await ShiftDtoAsync(s) : NoContent();

    /// <summary>
    /// Car login: the driver starts a shift in the car with this number (= car title on the map) or registration.
    /// The car's running shift (another driver) and the driver's running shift in another car end at once with reason
    /// takeover (user's choice); the same car again just goes on with the running shift.
    /// </summary>
    [HttpPost("shift/start")]
    public async Task<ActionResult<DriverShiftDto>> StartShift(StartShiftRequest req)
    {
        var car = req.Vehicle?.Trim() ?? "";
        var registration = Registration.Normalize(car);
        var vehicleId = await Db.Vehicles
            .Where(v => v.Active && !v.Blocked && (v.VehicleNumber == car || v.Registration == registration))
            .Select(v => (int?)v.Id).FirstOrDefaultAsync();
        if (vehicleId is null) return Problem(statusCode: 400, title: "Vehicle does not exist, is inactive or blocked");
        var shift = await shifts.StartAsync(DriverId, vehicleId.Value, req.DeviceId?.Trim());
        await notifier.UnitsChanged();
        return await ShiftDtoAsync(shift);
    }

    /// <summary>Logout from the car: the shift ends and the answer carries its totals. 409 when there is no running shift.</summary>
    [HttpPost("shift/end")]
    public async Task<ActionResult<DriverShiftDto>> EndShift()
    {
        if (await shifts.RunningAsync(DriverId) is not { } running) return NoShift();
        var ended = await shifts.EndAsync(running.Id, ShiftEndReason.Logout);
        await notifier.UnitsChanged();
        return await ShiftDtoAsync(ended!);
    }

    /// <summary>
    /// The app reports every few seconds while a shift runs: position (when it has one) and taximeter go to the car's
    /// unit_states row, and the report keeps the shift alive (a silent shift ends after ShiftTimeoutMinutes).
    /// </summary>
    [HttpPost("heartbeat")]
    public async Task<IActionResult> Heartbeat(HeartbeatRequest req)
    {
        if ((req.Lat is null) != (req.Lng is null)) return Problem(statusCode: 400, title: "Send both Lat and Lng or neither");
        if (await shifts.RunningAsync(DriverId) is not { } shift) return NoShift();
        var state = await Db.UnitStates.FindAsync(shift.VehicleId);
        if (state is null) Db.UnitStates.Add(state = new UnitState { VehicleId = shift.VehicleId, ShiftId = shift.Id, DriverId = shift.DriverId });
        var now = DateTime.UtcNow;
        state.UpdatedAt = now;
        state.Position = req.Lat is not null;
        if (req.Lat is not null)
        {
            state.Lat = req.Lat;
            state.Lng = req.Lng;
            state.Heading = req.Heading;
            state.PositionAt = now;
        }
        if (req.Taximeter is not null) state.Taximeter = req.Taximeter;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// Pause button: the driver takes a break (user's choice: pause time = Pause button). Pressing it again while on
    /// pause changes nothing. 409 when the driver has no running shift.
    /// </summary>
    [HttpPost("pause")]
    public async Task<ActionResult<DriverShiftDto>> Pause() =>
        await shifts.PauseAsync(DriverId) is { } s ? await ShiftDtoAsync(s) : NoShift();

    /// <summary>Back from the break: its time is added to the shift's pause total. 409 when there is no running shift.</summary>
    [HttpPost("resume")]
    public async Task<ActionResult<DriverShiftDto>> Resume() =>
        await shifts.ResumeAsync(DriverId) is { } s ? await ShiftDtoAsync(s) : NoShift();

    /// <summary>
    /// Rides offered to the driver and still waiting for an answer (also pushed live: event "offer"). ExpiresAt = when it
    /// times out (only while logged in to a car; then the ride goes back to the call center).
    /// </summary>
    [HttpGet("offers")]
    public Task<List<DriverOfferDto>> Offers() => offers.DriverOffersAsync(DriverId);

    /// <summary>The driver takes the offered ride (assigning → assigned). 409 when it was taken back, timed out or answered.</summary>
    [HttpPost("offers/{id:long}/accept")]
    public Task<ActionResult<DriverOfferDto>> Accept(long id) => AnswerAsync(id, true);

    /// <summary>The driver turns the ride down: it goes back to Ordered and the call center is told. 409 like accept.</summary>
    [HttpPost("offers/{id:long}/decline")]
    public Task<ActionResult<DriverOfferDto>> Decline(long id) => AnswerAsync(id, false);

    private async Task<ActionResult<DriverOfferDto>> AnswerAsync(long id, bool accept)
    {
        var (status, error) = await offers.AnswerAsync(DriverId, id, accept);
        if (error is not null) return Problem(statusCode: status, title: error);
        return (await offers.DriverOffersAsync(DriverId, id)).Single();
    }

    private async Task<DriverShiftDto> ShiftDtoAsync(DriverShift s) =>
        new(s.Id, s.VehicleId, await Db.Vehicles.Where(v => v.Id == s.VehicleId).Select(v => v.VehicleNumber).SingleAsync(),
            s.StartedAt, s.PauseStartedAt, s.PauseSeconds, s.EndedAt, s.EndReason, s.RidesOffered, s.RidesAccepted,
            s.RidesCompleted, s.StreetPickups, s.Earned, s.Cash, s.Card, s.Invoice);

    private ObjectResult NoShift() =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: "No running shift. Log in to a car first.");

    private ObjectResult InvalidLogin() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Wrong phone number or password");

    private ObjectResult Locked(TimeSpan left) =>
        Problem(statusCode: StatusCodes.Status401Unauthorized,
            title: $"Too many wrong passwords. The account is locked for {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min.");
}

public record DriverLoginRequest([Required] string? Phone, [Required] string? Password);
public record DriverLoginResponse(string Token, DateTime ExpiresAt, MessageDriverDto Driver);
public record DriverReadRequest(long UpToId);

/// <param name="Vehicle">Car number (= car title on the map).</param>
/// <param name="PauseStartedAt">Start of the running pause; null = working.</param>
/// <param name="PauseSeconds">Pause time so far, without the running pause.</param>
/// <param name="EndedAt">Set once the shift ended; the totals after it are filled then (null while it runs).</param>
public record DriverShiftDto(long Id, int VehicleId, string? Vehicle, DateTime StartedAt, DateTime? PauseStartedAt, int PauseSeconds,
    DateTime? EndedAt, ShiftEndReason? EndReason, int? RidesOffered, int? RidesAccepted, int? RidesCompleted, int? StreetPickups,
    decimal? Earned, decimal? Cash, decimal? Card, decimal? Invoice);

/// <param name="Vehicle">Car number (as on the map) or registration.</param>
/// <param name="DeviceId">Phone / app install id.</param>
public record StartShiftRequest([Required] string? Vehicle, [MaxLength(100)] string? DeviceId);

/// <param name="Taximeter">Taximeter state, when the car reports one.</param>
public record HeartbeatRequest([Range(-90, 90)] decimal? Lat, [Range(-180, 180)] decimal? Lng, [Range(0, 359)] short? Heading,
    short? Taximeter);
