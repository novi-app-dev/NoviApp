using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Bots;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Chat bots for ordering a taxi (Telegram, WhatsApp, Viber): the platforms' webhooks (anonymous, checked by secret /
/// signature) and the admin settings (System settings → Chat bots).
/// </summary>
public class BotsController(TaxiDbContext db, ChatBotStore store, ChatBotEngine engine, TelegramChannel telegram,
    IEnumerable<IChatChannel> channels, ILogger<BotsController> log) : ApiControllerBase(db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ---- webhooks ----

    /// <summary>Telegram: the secret in the URL and the X-Telegram-Bot-Api-Secret-Token header (set by Connect) must match.</summary>
    [HttpPost("/api/bots/telegram/{secret}")]
    [AllowAnonymous]
    public async Task<IActionResult> Telegram(string secret, CancellationToken ct)
    {
        var bot = await store.GetAsync(ChatChannel.Telegram, ct);
        if (bot is not { Ready: true } || !Same(secret, bot.WebhookSecret)
            || !Same(Request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString(), bot.WebhookSecret))
            return Unauthorized();
        var update = await JsonSerializer.DeserializeAsync<JsonElement>(Request.Body, Json, ct);
        var (message, callbackId) = TelegramChannel.Parse(update);
        if (callbackId is not null) await telegram.AnswerCallbackAsync(bot, callbackId, ct);
        if (message is not null) await engine.HandleAsync(bot, message, ct);
        return Ok();
    }

    /// <summary>WhatsApp (Meta) webhook check: answers the challenge when the verify token is the bot's secret.</summary>
    [HttpGet("/api/bots/whatsapp")]
    [AllowAnonymous]
    public async Task<IActionResult> WhatsAppVerify([FromQuery(Name = "hub.mode")] string? mode,
        [FromQuery(Name = "hub.verify_token")] string? token, [FromQuery(Name = "hub.challenge")] string? challenge, CancellationToken ct)
    {
        var bot = await store.GetAsync(ChatChannel.Whatsapp, ct);
        return mode == "subscribe" && bot?.WebhookSecret is { } secret && Same(token, secret) && challenge is not null
            ? Content(challenge, "text/plain")
            : StatusCode(StatusCodes.Status403Forbidden);
    }

    /// <summary>WhatsApp messages; signed with the app secret (X-Hub-Signature-256).</summary>
    [HttpPost("/api/bots/whatsapp")]
    [AllowAnonymous]
    public async Task<IActionResult> WhatsApp(CancellationToken ct)
    {
        var bot = await store.GetAsync(ChatChannel.Whatsapp, ct);
        var body = await BodyAsync(ct);
        if (bot is not { Ready: true } || !WhatsAppChannel.SignatureOk(Request.Headers["X-Hub-Signature-256"].ToString(), body, bot.AppSecret))
            return Unauthorized();
        foreach (var message in WhatsAppChannel.Parse(JsonDocument.Parse(body).RootElement))
            await engine.HandleAsync(bot, message, ct);
        return Ok();
    }

    /// <summary>Viber callbacks; signed with the auth token (X-Viber-Content-Signature). Opening the chat gets the welcome in the answer.</summary>
    [HttpPost("/api/bots/viber/{secret}")]
    [AllowAnonymous]
    public async Task<IActionResult> Viber(string secret, CancellationToken ct)
    {
        var bot = await store.GetAsync(ChatChannel.Viber, ct);
        var body = await BodyAsync(ct);
        if (bot is not { Ready: true } || !Same(secret, bot.WebhookSecret)
            || !ViberChannel.SignatureOk(Request.Headers["X-Viber-Content-Signature"].ToString(), body, bot.Token))
            return Unauthorized();
        var (ev, message) = ViberChannel.Parse(JsonDocument.Parse(body).RootElement);
        if (ev == "conversation_started" && message is not null)
            return Content(ViberChannel.Message(bot, null, await engine.WelcomeAsync(message, ct)).ToJsonString(), "application/json");
        if (message is not null) await engine.HandleAsync(bot, message, ct);
        return Ok();
    }

    private async Task<byte[]> BodyAsync(CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await Request.Body.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    // ---- admin settings ----

    [HttpGet("/api/settings/bots")]
    [Authorize(Policy = Policies.Admin)]
    public async Task<List<ChatBotDto>> List(CancellationToken ct) =>
        [.. (await Db.ChatBots.AsNoTracking().OrderBy(b => b.Channel).ToListAsync(ct)).Select(ToDto)];

    /// <summary>Saves a bot. Token / app secret: null = unchanged, "" = removed (never sent back).</summary>
    [HttpPut("/api/settings/bots/{channel}")]
    [Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<ChatBotDto>> Save(string channel, ChatBotRequest req, CancellationToken ct)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (await FindAsync(channel, ct) is not { } row) return NotFound();
        if (req.Token is not null) row.Token = req.Token.Trim().Length == 0 ? null : store.Protect(req.Token.Trim());
        if (req.AppSecret is not null) row.AppSecret = req.AppSecret.Trim().Length == 0 ? null : store.Protect(req.AppSecret.Trim());
        if (req.PhoneNumberId is not null) row.PhoneNumberId = req.PhoneNumberId.Trim().Length == 0 ? null : req.PhoneNumberId.Trim();
        row.Enabled = req.Enabled;
        if (row.Enabled)
        {
            if (row.Token is null) return Problem(statusCode: 400, title: "Enter the bot token");
            if (row.Channel == ChatChannel.Whatsapp && row.PhoneNumberId is null)
                return Problem(statusCode: 400, title: "Enter the phone number id");
            if (row.Channel == ChatChannel.Whatsapp && row.AppSecret is null)
                return Problem(statusCode: 400, title: "Enter the app secret");
        }
        row.WebhookSecret ??= ChatBotStore.NewSecret();
        row.UpdatedAt = DateTime.UtcNow;
        row.UpdatedById = userId;
        await Db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    /// <summary>
    /// Registers the webhook with the platform (Telegram, Viber; Telegram without a public HTTPS address switches to polling)
    /// or checks the WhatsApp token; the result is kept in lastError / botName.
    /// </summary>
    [HttpPost("/api/settings/bots/{channel}/connect")]
    [Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<ChatBotDto>> Connect(string channel, CancellationToken ct)
    {
        if (await FindAsync(channel, ct) is not { } row) return NotFound();
        if (row.Token is null) return Problem(statusCode: 400, title: "Enter the bot token");
        row.WebhookSecret ??= ChatBotStore.NewSecret();
        var bot = store.ToConfig(row);
        try
        {
            var platform = channels.First(c => c.Channel == row.Channel);
            row.BotName = await platform.ConnectAsync(bot, store.WebhookUrl(row.Channel, row.WebhookSecret), ct) ?? row.BotName;
            row.LastError = null;
        }
        catch (Exception e) when (e is ChatPlatformException or HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning(e, "Connecting the {Channel} bot failed", row.Channel);
            row.LastError = e.Message.Length <= 500 ? e.Message : e.Message[..500];
        }
        await Db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    private async Task<ChatBot?> FindAsync(string channel, CancellationToken ct) =>
        Enum.TryParse<ChatChannel>(channel, ignoreCase: true, out var c) && c != ChatChannel.Signal
            ? await Db.ChatBots.FirstOrDefaultAsync(b => b.Channel == c, ct)
            : null;

    private ChatBotDto ToDto(ChatBot b) => new(b.Channel, b.Enabled, b.Token is not null, b.AppSecret is not null, b.PhoneNumberId,
        b.BotName, b.LastError, store.WebhookUrl(b.Channel, b.WebhookSecret),
        b.Channel == ChatChannel.Whatsapp ? b.WebhookSecret : null,
        b.Channel == ChatChannel.Telegram && store.TelegramPolls, b.UpdatedAt);
}

/// <param name="WebhookUrl">Where the platform sends the messages (needs a public HTTPS App:PublicUrl; null otherwise).</param>
/// <param name="VerifyToken">WhatsApp: paste into the Meta app's webhook settings together with the URL.</param>
/// <param name="Polling">Telegram reads messages by polling because there is no public HTTPS address.</param>
public record ChatBotDto(ChatChannel Channel, bool Enabled, bool HasToken, bool HasAppSecret, string? PhoneNumberId,
    string? BotName, string? LastError, string? WebhookUrl, string? VerifyToken, bool Polling, DateTime? UpdatedAt);

public record ChatBotRequest(bool Enabled, [MaxLength(500)] string? Token, [MaxLength(500)] string? AppSecret,
    [MaxLength(50)] string? PhoneNumberId);
