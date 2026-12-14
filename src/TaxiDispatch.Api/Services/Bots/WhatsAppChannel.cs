using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// WhatsApp Cloud API (Meta Graph API): POST /{phone-number-id}/messages with reply buttons (max 3, title ≤ 20
/// characters) or a list (max 10 rows, title ≤ 24) and the location request message. Webhooks are signed with the
/// app secret (X-Hub-Signature-256); the sender's wa_id is the customer's phone number.
/// </summary>
public class WhatsAppChannel(IHttpClientFactory httpClients, IConfiguration config) : IChatChannel
{
    public const string ClientName = "WhatsApp";
    public ChatChannel Channel => ChatChannel.Whatsapp;

    private string BaseUrl => (config["Bots:WhatsAppUrl"] is { Length: > 0 } u ? u : "https://graph.facebook.com/v21.0").TrimEnd('/');

    private async Task<JsonElement> CallAsync(ChatBotConfig bot, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var http = httpClients.CreateClient(ClientName);
        using var req = new HttpRequestMessage(method, $"{BaseUrl}/{path}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bot.Token);
        if (body is not null) req.Content = JsonContent.Create(body);
        using var res = await http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            var message = res.StatusCode.ToString();
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) message = m.GetString()!;
            }
            catch (JsonException) { }
            throw new ChatPlatformException("WhatsApp: " + message);
        }
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private Task Send(ChatBotConfig bot, JsonObject message, CancellationToken ct)
    {
        message["messaging_product"] = "whatsapp";
        return CallAsync(bot, HttpMethod.Post, $"{bot.PhoneNumberId}/messages", message, ct);
    }

    public async Task SendAsync(ChatBotConfig bot, string chatId, ChatReply reply, CancellationToken ct = default)
    {
        var buttons = reply.Buttons ?? [];
        if (reply.Ask == ChatAsk.Location)
        {
            await Send(bot, new JsonObject
            {
                ["to"] = chatId, ["type"] = "interactive",
                ["interactive"] = new JsonObject
                {
                    ["type"] = "location_request_message",
                    ["body"] = new JsonObject { ["text"] = reply.Text },
                    ["action"] = new JsonObject { ["name"] = "send_location" },
                },
            }, ct);
            // the last pickups can't go on the same message: a second one with the choices
            if (buttons.Count > 0)
                await Send(bot, Interactive(chatId, BotTexts.T(reply.Language, "Or choose one of your last pickups:"), buttons, reply.Language), ct);
            return;
        }
        // WhatsApp gives the phone number itself, so ChatAsk.Phone never comes here
        await Send(bot, buttons.Count == 0
            ? new JsonObject { ["to"] = chatId, ["type"] = "text", ["text"] = new JsonObject { ["body"] = reply.Text } }
            : Interactive(chatId, reply.Text, buttons, reply.Language), ct);
    }

    /// <summary>Up to 3 buttons = reply buttons; more = a list ("Choose").</summary>
    private static JsonObject Interactive(string to, string text, IReadOnlyList<ChatButton> buttons, string lang)
    {
        JsonObject interactive;
        if (buttons.Count <= 3)
            interactive = new JsonObject
            {
                ["type"] = "button",
                ["body"] = new JsonObject { ["text"] = text },
                ["action"] = new JsonObject
                {
                    ["buttons"] = new JsonArray([.. buttons.Select(b => (JsonNode)new JsonObject
                    {
                        ["type"] = "reply",
                        ["reply"] = new JsonObject { ["id"] = b.Data, ["title"] = Cut(b.Text, 20) },
                    })]),
                },
            };
        else
            interactive = new JsonObject
            {
                ["type"] = "list",
                ["body"] = new JsonObject { ["text"] = text },
                ["action"] = new JsonObject
                {
                    ["button"] = Cut(BotTexts.T(lang, "Choose"), 20),
                    ["sections"] = new JsonArray(new JsonObject
                    {
                        ["rows"] = new JsonArray([.. buttons.Take(10).Select(b => (JsonNode)new JsonObject
                        {
                            ["id"] = b.Data,
                            ["title"] = Cut(b.Text, 24),
                            // long addresses: the rest goes in the description
                            ["description"] = b.Text.Length > 24 ? Cut(b.Text, 72) : null,
                        })]),
                    }),
                },
            };
        return new JsonObject { ["to"] = to, ["type"] = "interactive", ["interactive"] = interactive };
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>WhatsApp has no webhook to register here (it is set in the Meta app); this checks the token + number id.</summary>
    public async Task<string?> ConnectAsync(ChatBotConfig bot, string? webhookUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(bot.PhoneNumberId)) throw new ChatPlatformException("WhatsApp: enter the phone number id");
        var info = await CallAsync(bot, HttpMethod.Get, $"{bot.PhoneNumberId}?fields=display_phone_number,verified_name", null, ct);
        return info.ValueKind == JsonValueKind.Object && info.TryGetProperty("display_phone_number", out var n) ? n.GetString() : null;
    }

    /// <summary>X-Hub-Signature-256 = "sha256=" + hex HMAC-SHA256 of the raw body with the app secret.</summary>
    public static bool SignatureOk(string? header, byte[] body, string? appSecret)
    {
        if (string.IsNullOrEmpty(appSecret) || header is null || !header.StartsWith("sha256=")) return false;
        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), body));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(header["sha256=".Length..].ToLowerInvariant()));
    }

    /// <summary>The customers' messages in one webhook call (statuses and other changes are skipped).</summary>
    public static List<ChatIncoming> Parse(JsonElement root)
    {
        var list = new List<ChatIncoming>();
        foreach (var entry in Array(root, "entry"))
        foreach (var change in Array(entry, "changes"))
        {
            if (!change.TryGetProperty("value", out var value)) continue;
            var names = Array(value, "contacts").ToDictionary(c => Str(c, "wa_id") ?? "",
                c => c.TryGetProperty("profile", out var p) ? Str(p, "name") : null);
            foreach (var m in Array(value, "messages"))
            {
                var from = Str(m, "from");
                if (from is null) continue;
                names.TryGetValue(from, out var name);
                var phone = "+" + from;
                switch (Str(m, "type"))
                {
                    case "text":
                        list.Add(new(ChatChannel.Whatsapp, from, name, m.GetProperty("text").GetProperty("body").GetString(), Phone: phone));
                        break;
                    case "location":
                        var loc = m.GetProperty("location");
                        list.Add(new(ChatChannel.Whatsapp, from, name, Location: new GeoPoint(loc.GetProperty("latitude").GetDouble(),
                            loc.GetProperty("longitude").GetDouble()), Phone: phone));
                        break;
                    case "interactive":
                        var i = m.GetProperty("interactive");
                        var picked = i.TryGetProperty("button_reply", out var br) ? br : i.TryGetProperty("list_reply", out var lr) ? lr : default;
                        if (picked.ValueKind == JsonValueKind.Object)
                            list.Add(new(ChatChannel.Whatsapp, from, name, Phone: phone, Data: Str(picked, "id")));
                        break;
                    case "button":   // quick reply of a template message
                        list.Add(new(ChatChannel.Whatsapp, from, name, Phone: phone, Data: m.GetProperty("button").TryGetProperty("payload", out var pl) ? pl.GetString() : null));
                        break;
                    default:         // pictures, voice…: answered with the current question
                        list.Add(new(ChatChannel.Whatsapp, from, name, Phone: phone));
                        break;
                }
            }
        }
        return list;
    }

    private static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
