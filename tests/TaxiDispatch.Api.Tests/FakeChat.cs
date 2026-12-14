using System.Collections.Concurrent;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Stands in for the Telegram / WhatsApp / Viber APIs: records every request, answers "ok" in each one's format.</summary>
public class FakeChat : HttpMessageHandler
{
    public record Sent(string Url, string Body)
    {
        public JsonElement Json => JsonDocument.Parse(Body).RootElement;
    }

    private readonly ConcurrentQueue<Sent> _sent = new();

    /// <summary>Requests whose body mentions this chat id (Telegram chat_id, WhatsApp to, Viber receiver).</summary>
    public List<Sent> To(string chatId) =>
        [.. _sent.Where(s => s.Body.Contains($"\"{chatId}\"") || s.Body.Contains($":{chatId},") || s.Body.Contains($":{chatId}}}"))];

    public List<Sent> All => [.. _sent];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        _sent.Enqueue(new(request.RequestUri!.ToString(), body));
        // Telegram: ok + result; Viber: status 0 + name; WhatsApp: any 2xx json
        const string ok = """{"ok":true,"result":{"message_id":1,"username":"test_taxi_bot"},"status":0,"name":"Test taxi","display_phone_number":"+386 1 000 000","messages":[{"id":"wamid.1"}]}""";
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(ok, System.Text.Encoding.UTF8, "application/json"),
        };
    }
}
