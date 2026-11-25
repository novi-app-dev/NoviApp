using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Call center side of the driver messages (user's choices: one driver at a time, messages panel, send from the map /
/// ride details, quick texts). Every dispatcher sees every conversation; a driver's message counts as read once any
/// dispatcher opened it. The driver side is <see cref="DriverAppController"/>.
/// </summary>
public class MessagesController(TaxiDbContext db, DispatchNotifier notifier, UnitTracker tracker) : ApiControllerBase(db)
{
    public const int MaxCanned = 50;

    /// <summary>Drivers with messages, newest conversation first (at most 200), with the last message and unread count.</summary>
    [HttpGet("conversations")]
    public async Task<ActionResult<List<ConversationDto>>> Conversations()
    {
        // copies of broadcasts are left out (they would put every driver on the list); see Broadcasts()
        var stats = await Db.DriverMessages
            .Where(m => m.BroadcastId == null)
            .GroupBy(m => m.DriverId)
            .Select(g => new
            {
                DriverId = g.Key,
                LastId = g.Max(m => m.Id),
                Unread = g.Count(m => m.Direction == MessageDirection.FromDriver && m.ReadAt == null)
            })
            .OrderByDescending(s => s.LastId).Take(200).ToListAsync();
        var lastIds = stats.Select(s => s.LastId).ToList();
        var last = await Db.DriverMessages.Where(m => lastIds.Contains(m.Id))
            .Select(DriverMessageDto.Projection).ToDictionaryAsync(m => m.DriverId);
        var driverIds = stats.Select(s => s.DriverId).ToList();
        var drivers = await Db.Drivers.Where(d => driverIds.Contains(d.Id))
            .Select(MessageDriverDto.Projection).ToDictionaryAsync(d => d.Id);
        return stats.Select(s => new ConversationDto(drivers[s.DriverId], last[s.DriverId], s.Unread)).ToList();
    }

    /// <summary>Unread messages from drivers (header badge): total and the drivers who wrote them.</summary>
    [HttpGet("unread")]
    public async Task<UnreadDto> Unread()
    {
        var byDriver = await Db.DriverMessages
            .Where(m => m.Direction == MessageDirection.FromDriver && m.ReadAt == null)
            .GroupBy(m => m.DriverId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        return new UnreadDto(byDriver.Sum(x => x.Count), byDriver.Select(x => x.Key).ToList());
    }

    /// <summary>One driver's messages, oldest first: the newest <paramref name="limit"/>, or those before id <paramref name="before"/>.</summary>
    [HttpGet("driver/{driverId:int}")]
    public async Task<ActionResult<ThreadDto>> Thread(int driverId, long? before, int limit = 50)
    {
        var driver = await Db.Drivers.Where(d => d.Id == driverId).Select(MessageDriverDto.Projection).FirstOrDefaultAsync();
        if (driver is null) return NotFound();
        limit = Math.Clamp(limit, 1, 200);
        var page = await Db.DriverMessages
            .Where(m => m.DriverId == driverId && (before == null || m.Id < before))
            .OrderByDescending(m => m.Id).Take(limit + 1)
            .Select(DriverMessageDto.Projection).ToListAsync();
        var more = page.Count > limit;
        var messages = page.Take(limit).Reverse().ToList();
        return new ThreadDto(driver, messages, more);
    }

    /// <summary>Sends a message to the driver (pushed to the driver app; it is also there when the app asks).</summary>
    [HttpPost("driver/{driverId:int}")]
    public async Task<ActionResult<DriverMessageDto>> Send(int driverId, SendMessageRequest req)
    {
        if (ActingUserId is not int userId) return NoActingUser();
        if (DriverMessageText.Check(req.Text) is { } textError) return Problem(statusCode: 400, title: textError);
        if (!await Db.Drivers.AnyAsync(d => d.Id == driverId)) return NotFound();
        if (req.RideId is { } rideId && !await Db.Rides.AnyAsync(r => r.Id == rideId))
            return Problem(statusCode: 400, title: "Ride not found");

        var m = new DriverMessage
        {
            DriverId = driverId, Direction = MessageDirection.ToDriver, Text = req.Text!.Trim(), SentById = userId,
            SentAt = DateTime.UtcNow, RideId = req.RideId
        };
        Db.DriverMessages.Add(m);
        await Db.SaveChangesAsync();
        var dto = await Db.DriverMessages.Where(x => x.Id == m.Id).Select(DriverMessageDto.Projection).SingleAsync();
        await notifier.MessageToDriver(driverId, dto);
        await notifier.MessagesChanged(driverId, dto);
        return dto;
    }

    /// <summary>Marks the driver's messages as read by the logged-in dispatcher (opening the conversation).</summary>
    [HttpPost("driver/{driverId:int}/read")]
    public async Task<IActionResult> Read(int driverId)
    {
        if (ActingUserId is not int userId) return NoActingUser();
        var now = DateTime.UtcNow;
        var changed = await Db.DriverMessages
            .Where(m => m.DriverId == driverId && m.Direction == MessageDirection.FromDriver && m.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ReadAt, now).SetProperty(m => m.ReadById, userId));
        if (changed > 0) await notifier.MessagesChanged(driverId, null);
        return NoContent();
    }

    /// <summary>Messages sent to many drivers, newest first (at most <paramref name="limit"/>), with how many read them.</summary>
    [HttpGet("broadcasts")]
    public Task<List<BroadcastDto>> Broadcasts(int limit = 30) =>
        Db.MessageBroadcasts.OrderByDescending(b => b.Id).Take(Math.Clamp(limit, 1, 200))
            .Select(b => new BroadcastDto(b.Id, b.Audience, b.Text, b.SentBy.FullName, b.SentAt, b.Recipients,
                Db.DriverMessages.Count(m => m.BroadcastId == b.Id && m.ReadAt != null)))
            .ToListAsync();

    /// <summary>How many drivers a broadcast would reach now (all active drivers / drivers of cars online in the feed).</summary>
    [HttpGet("broadcasts/recipients")]
    public async Task<BroadcastRecipientsDto> Recipients(CancellationToken ct)
    {
        var all = await Db.Drivers.CountAsync(d => d.Active, ct);
        var working = await WorkingDriverIdsAsync(ct);
        return new BroadcastRecipientsDto(all, working?.Count, working is not null);
    }

    /// <summary>
    /// One message to many drivers: every active driver (All) or the drivers of the cars online in the live car feed
    /// right now (Working = the driver on the car's ride, else the car's default drivers). Each driver gets their own copy.
    /// </summary>
    [HttpPost("broadcasts")]
    public async Task<ActionResult<BroadcastDto>> Broadcast(BroadcastRequest req, CancellationToken ct)
    {
        if (ActingUserId is not int userId) return NoActingUser();
        if (DriverMessageText.Check(req.Text) is { } textError) return Problem(statusCode: 400, title: textError);
        List<int> driverIds;
        if (req.Audience == BroadcastAudience.Working)
        {
            if (await WorkingDriverIdsAsync(ct) is not { } working)
                return Problem(statusCode: 409, title: "The car feed is down, so it is not known who is working");
            driverIds = working;
        }
        else driverIds = await Db.Drivers.Where(d => d.Active).Select(d => d.Id).ToListAsync(ct);
        if (driverIds.Count == 0) return Problem(statusCode: 400, title: "No drivers to send the message to");

        var now = DateTime.UtcNow;
        var text = req.Text!.Trim();
        var broadcast = new MessageBroadcast { Audience = req.Audience!.Value, Text = text, SentById = userId, SentAt = now, Recipients = driverIds.Count };
        Db.MessageBroadcasts.Add(broadcast);
        await Db.SaveChangesAsync(ct);
        var copies = driverIds.Select(id => new DriverMessage
        {
            DriverId = id, Direction = MessageDirection.ToDriver, Text = text, SentById = userId, SentAt = now, BroadcastId = broadcast.Id
        }).ToList();
        Db.DriverMessages.AddRange(copies);
        await Db.SaveChangesAsync(ct);

        var ids = copies.Select(c => c.Id).ToList();
        foreach (var dto in await Db.DriverMessages.Where(m => ids.Contains(m.Id)).Select(DriverMessageDto.Projection).ToListAsync(ct))
            await notifier.MessageToDriver(dto.DriverId, dto);
        await notifier.MessagesChanged(0, null);
        var sentBy = await Db.Users.Where(u => u.Id == userId).Select(u => u.FullName).SingleAsync(ct);
        return new BroadcastDto(broadcast.Id, broadcast.Audience, text, sentBy, now, driverIds.Count, 0);
    }

    /// <summary>Drivers of the cars online in the feed (status ≥ 0), or null while the feed is down.</summary>
    private async Task<List<int>?> WorkingDriverIdsAsync(CancellationToken ct)
    {
        var snapshot = tracker.Current;
        if (!snapshot.FeedOk) return null;
        var online = snapshot.Units.Where(u => u.Status >= 0).ToList();
        if (online.Count == 0) return [];
        var matched = await UnitMatcher.MatchAsync(Db, online, ct);
        return matched.SelectMany(m => m.Drivers).Select(d => d.Driver.Id).Distinct().ToList();
    }

    /// <summary>Predefined messages of one audience (dispatcher / driver) in the admin's order.</summary>
    [HttpGet("canned/{audience}")]
    public async Task<ActionResult<List<CannedMessageDto>>> Canned(string audience) =>
        ParseAudience(audience) is { } a ? await CannedList(Db, a) : NotFound();

    /// <summary>Replaces one audience's predefined messages with this list (order = position). Blank lines are dropped.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("canned/{audience}")]
    public async Task<ActionResult<List<CannedMessageDto>>> SaveCanned(string audience, CannedMessagesRequest req)
    {
        if (ParseAudience(audience) is not { } a) return NotFound();
        var texts = (req.Texts ?? []).Select(t => t?.Trim() ?? "").Where(t => t.Length > 0).ToList();
        if (texts.Count > MaxCanned) return Problem(statusCode: 400, title: $"At most {MaxCanned} quick messages");
        if (texts.Any(t => t.Length > DriverMessage.MaxLength))
            return Problem(statusCode: 400, title: $"A message can have at most {DriverMessage.MaxLength} characters");

        var rows = await Db.CannedMessages.Where(c => c.Audience == a).OrderBy(c => c.Position).ThenBy(c => c.Id).ToListAsync();
        for (var i = 0; i < texts.Count; i++)
        {
            if (i < rows.Count) { rows[i].Text = texts[i]; rows[i].Position = i; }
            else Db.CannedMessages.Add(new CannedMessage { Audience = a, Text = texts[i], Position = i });
        }
        Db.CannedMessages.RemoveRange(rows.Skip(texts.Count));
        await Db.SaveChangesAsync();
        return await CannedList(Db, a);
    }

    internal static Task<List<CannedMessageDto>> CannedList(TaxiDbContext db, CannedAudience audience) =>
        db.CannedMessages.Where(c => c.Audience == audience).OrderBy(c => c.Position).ThenBy(c => c.Id)
            .Select(c => new CannedMessageDto(c.Id, c.Text)).ToListAsync();

    private static CannedAudience? ParseAudience(string value) => value.ToLowerInvariant() switch
    {
        "dispatcher" => CannedAudience.Dispatcher,
        "driver" => CannedAudience.Driver,
        _ => null
    };
}

public static class DriverMessageText
{
    /// <summary>English error title for a bad message text, or null when it is fine.</summary>
    public static string? Check(string? text) =>
        string.IsNullOrWhiteSpace(text) ? "Write a message"
        : text.Trim().Length > DriverMessage.MaxLength ? $"A message can have at most {DriverMessage.MaxLength} characters"
        : null;
}

/// <param name="Direction">ToDriver (from the call center) or FromDriver.</param>
/// <param name="DriverName">"Name Surname" of the driver (for the call center's "new message" toast).</param>
/// <param name="SentBy">Dispatcher's full name (ToDriver only).</param>
/// <param name="BroadcastId">Set when this is a driver's copy of a message to many drivers.</param>
public record DriverMessageDto(long Id, int DriverId, string DriverName, MessageDirection Direction, string Text,
    DateTime SentAt, int? SentById, string? SentBy, DateTime? ReadAt, long? RideId, long? BroadcastId)
{
    public static readonly System.Linq.Expressions.Expression<Func<DriverMessage, DriverMessageDto>> Projection =
        m => new DriverMessageDto(m.Id, m.DriverId, m.Driver.Name + " " + m.Driver.Surname, m.Direction, m.Text, m.SentAt,
            m.SentById, m.SentBy == null ? null : m.SentBy.FullName, m.ReadAt, m.RideId, m.BroadcastId);
}

/// <param name="Read">How many of the drivers have read it.</param>
public record BroadcastDto(long Id, BroadcastAudience Audience, string Text, string SentBy, DateTime SentAt, int Recipients, int Read);

/// <param name="Working">Drivers of cars online now; null while the car feed is down.</param>
public record BroadcastRecipientsDto(int All, int? Working, bool FeedOk);
public record BroadcastRequest([Required] string? Text, [Required] BroadcastAudience? Audience);

/// <param name="Vehicle">Number of the driver's default vehicle (= car title on the map).</param>
public record MessageDriverDto(int Id, string Name, string Surname, string? DriverNumber, string? Vehicle, bool Active)
{
    public static readonly System.Linq.Expressions.Expression<Func<Driver, MessageDriverDto>> Projection =
        d => new MessageDriverDto(d.Id, d.Name, d.Surname, d.DriverNumber,
            d.DefaultVehicle == null ? null : d.DefaultVehicle.VehicleNumber, d.Active);
}

public record ConversationDto(MessageDriverDto Driver, DriverMessageDto Last, int Unread);
public record UnreadDto(int Count, List<int> DriverIds);
public record ThreadDto(MessageDriverDto Driver, List<DriverMessageDto> Messages, bool More);
public record CannedMessageDto(int Id, string Text);

/// <param name="RideId">Ride the message is about (sent from ride details).</param>
public record SendMessageRequest([Required] string? Text, long? RideId);
public record CannedMessagesRequest(List<string?>? Texts);
