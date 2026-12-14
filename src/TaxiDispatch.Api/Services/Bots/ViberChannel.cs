using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// Viber REST Bot API (https://developers.viber.com/docs/api/rest-bot-api/): send_message with a keyboard
/// (reply buttons, "share-phone", "location-picker"), set_webhook. Callbacks are signed with the auth token
/// (X-Viber-Content-Signature = hex HMAC-SHA256 of the body). Viber gives the phone only via "share-phone".
/// </summary>
public class ViberChannel(IHttpClientFactory httpClients, IConfiguration config) : IChatChannel
{
    public const string ClientName = "Viber";
    public ChatChannel Channel => ChatChannel.Viber;

    private string BaseUrl => (config["Bots:ViberUrl"] is { Length: > 0 } u ? u : "https://chatapi.viber.com/pa").TrimEnd('/');

    private async Task<JsonElement> CallAsync(ChatBotConfig bot, string method, object body, CancellationToken ct)
    {
        var http = httpClients.CreateClient(ClientName);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/{method}") { Content = JsonContent.Create(body) };
        req.Headers.Add("X-Viber-Auth-Token", bot.Token);
        using var res = await http.SendAsync(req, ct);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>(ct);
        // Viber answers 200 with status 0 = ok, else status_message
        if (!res.IsSuccessStatusCode || !json.TryGetProperty("status", out var status) || status.GetInt32() != 0)
            throw new ChatPlatformException("Viber: " + (json.TryGetProperty("status_message", out var m) ? m.GetString() : res.StatusCode.ToString()));
        return json;
    }

    public Task SendAsync(ChatBotConfig bot, string chatId, ChatReply reply, CancellationToken ct = default) =>
        CallAsync(bot, "send_message", Message(bot, chatId, reply), ct);

    /// <summary>The message body (also the welcome answer to conversation_started).</summary>
    public static JsonObject Message(ChatBotConfig bot, string? receiver, ChatReply reply)
    {
        var msg = new JsonObject
        {
            ["min_api_version"] = 3,   // share-phone needs 3
            ["sender"] = new JsonObject { ["name"] = Cut(bot.BotName ?? "Taxi", 28) },
            ["type"] = "text",
            ["text"] = reply.Text,
        };
        if (receiver is not null) msg["receiver"] = receiver;
        var buttons = new JsonArray();
        if (reply.Ask == ChatAsk.Phone)
            buttons.Add(Button(BotTexts.T(reply.Language, "Share phone number"), "share-phone", "phone"));
        if (reply.Ask == ChatAsk.Location)
            buttons.Add(Button(BotTexts.T(reply.Language, "Send my location"), "location-picker", "location"));
        var short3 = (reply.Buttons ?? []).All(b => b.Text.Length <= 3);
        foreach (var b in reply.Buttons ?? [])
            buttons.Add(Button(b.Text, "reply", b.Data, short3 ? 1 : 6));
        if (buttons.Count > 0)
            msg["keyboard"] = new JsonObject { ["Type"] = "keyboard", ["DefaultHeight"] = false, ["Buttons"] = buttons };
        return msg;
    }

    private static JsonObject Button(string text, string action, string body, int columns = 6) => new()
    {
        ["Columns"] = columns, ["Rows"] = 1, ["Text"] = text, ["ActionType"] = action, ["ActionBody"] = body,
        ["BgColor"] = "#f2f1fe",
    };

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    public async Task<string?> ConnectAsync(ChatBotConfig bot, string? webhookUrl, CancellationToken ct = default)
    {
        if (webhookUrl is null)
            throw new ChatPlatformException("Viber needs a public HTTPS address (App:PublicUrl) for its webhook");
        await CallAsync(bot, "set_webhook", new
        {
            url = webhookUrl,
            event_types = new[] { "conversation_started", "failed" },
            send_name = true,
            send_photo = false,
        }, ct);
        var info = await CallAsync(bot, "get_account_info", new { }, ct);
        return info.TryGetProperty("name", out var n) ? n.GetString() : null;
    }

    public static bool SignatureOk(string? header, byte[] body, string? token)
    {
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(header)) return false;
        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), body));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(header.ToLowerInvariant()));
    }

    /// <summary>
    /// A callback → (event, the customer's message). Events: "message" (the message), "conversation_started" (the user
    /// opened the chat: answered in the response body), "webhook" / "subscribed" / "delivered" / … (nothing to do).
    /// </summary>
    public static (string Event, ChatIncoming? Message) Parse(JsonElement root)
    {
        var ev = root.TryGetProperty("event", out var e) ? e.GetString() ?? "" : "";
        if (ev == "conversation_started" && root.TryGetProperty("user", out var user))
            return (ev, new ChatIncoming(ChatChannel.Viber, Str(user, "id") ?? "", Str(user, "name"), Language: Str(user, "language")));
        if (ev != "message" || !root.TryGetProperty("sender", out var sender) || !root.TryGetProperty("message", out var m))
            return (ev, null);
        var id = Str(sender, "id") ?? "";
        var name = Str(sender, "name");
        var lang = Str(sender, "language");
        return Str(m, "type") switch
        {
            "location" when m.TryGetProperty("location", out var loc) => (ev, new ChatIncoming(ChatChannel.Viber, id, name,
                Location: new GeoPoint(loc.GetProperty("lat").GetDouble(), loc.GetProperty("lon").GetDouble()), Language: lang)),
            "contact" when m.TryGetProperty("contact", out var c) => (ev, new ChatIncoming(ChatChannel.Viber, id, name,
                Phone: Str(c, "phone_number") ?? "", Language: lang)),
            // a tapped reply button sends its ActionBody as the text
            _ => (ev, new ChatIncoming(ChatChannel.Viber, id, name, Str(m, "text"), Language: lang)),
        };
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
