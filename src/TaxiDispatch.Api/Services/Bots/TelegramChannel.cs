using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// Telegram Bot API (https://core.telegram.org/bots/api): sendMessage with inline buttons, a reply keyboard for
/// "Share phone number" (request_contact) / "Send my location" (request_location); setWebhook with a secret token,
/// or getUpdates polling (TelegramPoller) when there is no public HTTPS address.
/// </summary>
public class TelegramChannel(IHttpClientFactory httpClients, IConfiguration config) : IChatChannel
{
    public const string ClientName = "Telegram";
    public ChatChannel Channel => ChatChannel.Telegram;

    private string BaseUrl => (config["Bots:TelegramUrl"] is { Length: > 0 } u ? u : "https://api.telegram.org").TrimEnd('/');

    private async Task<JsonElement> CallAsync(ChatBotConfig bot, string method, object body, CancellationToken ct, TimeSpan? timeout = null)
    {
        var http = httpClients.CreateClient(ClientName);
        if (timeout is { } t) http.Timeout = t;
        using var res = await http.PostAsJsonAsync($"{BaseUrl}/bot{bot.Token}/{method}", body, ct);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (!res.IsSuccessStatusCode || !json.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
            throw new ChatPlatformException("Telegram: " + (json.TryGetProperty("description", out var d) ? d.GetString() : res.StatusCode.ToString()));
        return json.GetProperty("result");
    }

    public async Task SendAsync(ChatBotConfig bot, string chatId, ChatReply reply, CancellationToken ct = default)
    {
        var body = new JsonObject { ["chat_id"] = chatId, ["text"] = reply.Text };
        if (reply.Ask != ChatAsk.None)
        {
            // reply keyboard: the request button, then one text button per choice (tapping sends the label)
            var rows = new JsonArray
            {
                new JsonArray(new JsonObject
                {
                    ["text"] = reply.Ask == ChatAsk.Phone ? BotTexts.T(reply.Language, "Share phone number") : BotTexts.T(reply.Language, "Send my location"),
                    [reply.Ask == ChatAsk.Phone ? "request_contact" : "request_location"] = true,
                }),
            };
            foreach (var b in reply.Buttons ?? []) rows.Add(new JsonArray(new JsonObject { ["text"] = b.Text }));
            body["reply_markup"] = new JsonObject { ["keyboard"] = rows, ["resize_keyboard"] = true, ["one_time_keyboard"] = true };
        }
        else if (reply.Buttons is { Count: > 0 } buttons)
        {
            // short buttons (stars) side by side, others one per row
            var rows = new JsonArray();
            if (buttons.All(b => b.Text.Length <= 3))
                rows.Add(new JsonArray([.. buttons.Select(b => (JsonNode)new JsonObject { ["text"] = b.Text, ["callback_data"] = b.Data })]));
            else
                foreach (var b in buttons) rows.Add(new JsonArray(new JsonObject { ["text"] = b.Text, ["callback_data"] = b.Data }));
            body["reply_markup"] = new JsonObject { ["inline_keyboard"] = rows };
        }
        else body["reply_markup"] = new JsonObject { ["remove_keyboard"] = true };
        await CallAsync(bot, "sendMessage", body, ct);
    }

    public async Task<string?> ConnectAsync(ChatBotConfig bot, string? webhookUrl, CancellationToken ct = default)
    {
        var me = await CallAsync(bot, "getMe", new { }, ct);
        if (webhookUrl is null) await CallAsync(bot, "deleteWebhook", new { }, ct);   // polling
        else await CallAsync(bot, "setWebhook", new
        {
            url = webhookUrl,
            secret_token = bot.WebhookSecret,
            allowed_updates = new[] { "message", "callback_query" },
        }, ct);
        return me.TryGetProperty("username", out var u) ? "@" + u.GetString() : null;
    }

    /// <summary>Long polling: the updates after offset (waits up to timeoutSeconds for new ones).</summary>
    public async Task<List<JsonElement>> GetUpdatesAsync(ChatBotConfig bot, long offset, int timeoutSeconds, CancellationToken ct)
    {
        var result = await CallAsync(bot, "getUpdates", new { offset, timeout = timeoutSeconds, allowed_updates = new[] { "message", "callback_query" } },
            ct, TimeSpan.FromSeconds(timeoutSeconds + 15));
        return [.. result.EnumerateArray()];
    }

    /// <summary>Stops the spinner on a tapped inline button.</summary>
    public async Task AnswerCallbackAsync(ChatBotConfig bot, string callbackId, CancellationToken ct)
    {
        try { await CallAsync(bot, "answerCallbackQuery", new { callback_query_id = callbackId }, ct); }
        catch (Exception e) when (e is ChatPlatformException or HttpRequestException or TaskCanceledException) { }
    }

    /// <summary>One update → the customer's message (null = nothing for us) + the callback id to answer.</summary>
    public static (ChatIncoming? Message, string? CallbackId) Parse(JsonElement update)
    {
        if (update.TryGetProperty("callback_query", out var cb))
        {
            var from = cb.GetProperty("from");
            var chatId = cb.TryGetProperty("message", out var m) ? m.GetProperty("chat").GetProperty("id").GetRawText() : from.GetProperty("id").GetRawText();
            return (new ChatIncoming(ChatChannel.Telegram, chatId, NameOf(from), Data: Str(cb, "data"), Language: Str(from, "language_code")),
                Str(cb, "id"));
        }
        if (!update.TryGetProperty("message", out var msg)) return (null, null);
        var chat = msg.GetProperty("chat");
        if (Str(chat, "type") != "private") return (null, null);   // groups are not customers
        var sender = msg.TryGetProperty("from", out var f) ? f : chat;
        string? phone = null;
        if (msg.TryGetProperty("contact", out var contact))
        {
            // only the customer's own number counts (a forwarded contact has another user_id)
            var own = contact.TryGetProperty("user_id", out var uid) && sender.TryGetProperty("id", out var sid) && uid.GetRawText() == sid.GetRawText();
            phone = own ? Str(contact, "phone_number") : "";
        }
        GeoPoint? location = msg.TryGetProperty("location", out var loc)
            ? new GeoPoint(loc.GetProperty("latitude").GetDouble(), loc.GetProperty("longitude").GetDouble())
            : null;
        return (new ChatIncoming(ChatChannel.Telegram, chat.GetProperty("id").GetRawText(), NameOf(sender), Str(msg, "text"),
            location, phone, Language: Str(sender, "language_code")), null);
    }

    private static string? NameOf(JsonElement user) =>
        string.Join(' ', new[] { Str(user, "first_name"), Str(user, "last_name") }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } n ? n : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
