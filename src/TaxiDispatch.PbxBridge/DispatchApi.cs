using System.Net.Http.Json;

namespace TaxiDispatch.PbxBridge;

/// <summary>The TaxiDispatch call endpoints the bridge uses (X-Api-Key = Pbx:ApiKey of the API).</summary>
public interface IDispatchApi
{
    /// <summary>POST /api/calls/incoming; returns the call id, null when the API failed.</summary>
    Task<long?> IncomingAsync(string? phone, IReadOnlyCollection<string> extensions, CancellationToken ct);
    Task RingingAsync(long callId, IReadOnlyCollection<string> extensions, CancellationToken ct);
    Task AnsweredAsync(long callId, string extension, CancellationToken ct);
    Task EndAsync(long callId, bool isSuccessful, CancellationToken ct);
}

public sealed class DispatchApiClient(HttpClient http, ILogger<DispatchApiClient> log) : IDispatchApi
{
    public async Task<long?> IncomingAsync(string? phone, IReadOnlyCollection<string> extensions, CancellationToken ct)
    {
        var res = await PostAsync("api/calls/incoming", new { phone, extensions }, ct);
        if (res is null) return null;
        var body = await res.Content.ReadFromJsonAsync<IncomingResponse>(ct);
        return body?.CallId;
    }

    public Task RingingAsync(long callId, IReadOnlyCollection<string> extensions, CancellationToken ct) =>
        PostAsync($"api/calls/{callId}/ringing", new { extensions }, ct);

    public Task AnsweredAsync(long callId, string extension, CancellationToken ct) =>
        PostAsync($"api/calls/{callId}/answered", new { extension }, ct);

    public Task EndAsync(long callId, bool isSuccessful, CancellationToken ct) =>
        PostAsync($"api/calls/{callId}/end", new { isSuccessful }, ct);

    private async Task<HttpResponseMessage?> PostAsync(string path, object body, CancellationToken ct)
    {
        try
        {
            var res = await http.PostAsJsonAsync(path, body, ct);
            if (res.IsSuccessStatusCode) return res;
            log.LogWarning("POST {Path} returned {Status}", path, (int)res.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("POST {Path} failed: {Error}", path, ex.Message);
        }
        return null;
    }

    private sealed record IncomingResponse(long CallId);
}
