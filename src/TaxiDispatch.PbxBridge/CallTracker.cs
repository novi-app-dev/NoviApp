namespace TaxiDispatch.PbxBridge;

public sealed class AmiOptions
{
    public const string Section = "Ami";
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5038;
    public string User { get; set; } = "";
    public string Secret { get; set; } = "";
    /// <summary>Dialplan contexts of calls coming in from the outside (FreePBX: from-trunk / from-pstn).</summary>
    public string[] InboundContexts { get; set; } = ["from-trunk", "from-pstn", "from-did-direct"];
    /// <summary>Waits this long after a call starts for the first extensions to ring, then reports it with them.</summary>
    public int DebounceMs { get; set; } = 300;
}

/// <summary>
/// Turns AMI events into TaxiDispatch call API requests. A call = everything with the same Linkedid; the inbound
/// channel is the one whose Uniqueid equals the Linkedid.
/// <list type="bullet">
/// <item>Newchannel (inbound context, first channel) → after DebounceMs: POST calls/incoming with the ringing extensions</item>
/// <item>DialBegin → the extension rings (with incoming, or POST calls/{id}/ringing when already sent)</item>
/// <item>BridgeEnter / AgentConnect of another channel → POST calls/{id}/answered (first only)</item>
/// <item>Hangup of the inbound channel → POST calls/{id}/end (successful = answered)</item>
/// </list>
/// Requests of one call run in order; different calls don't wait for each other.
/// </summary>
public sealed class CallTracker(IDispatchApi api, AmiOptions options, ILogger<CallTracker> log)
{
    private sealed class Call
    {
        public required string InboundChannel;
        public required string? Phone;
        public readonly HashSet<string> Ringing = [];
        public bool IncomingSent;
        public bool Answered;
        public long? CallId;
        public Task Pending = Task.CompletedTask;
    }

    private readonly Dictionary<string, Call> _calls = [];
    private readonly object _lock = new();

    public int ActiveCalls { get { lock (_lock) return _calls.Count; } }

    /// <summary>Completes when every request queued so far has finished (tests, shutdown).</summary>
    public Task WhenIdle()
    {
        lock (_lock) return Task.WhenAll(_calls.Values.Select(c => c.Pending).Concat(_finished));
    }

    private readonly List<Task> _finished = [];

    public void Handle(IReadOnlyDictionary<string, string> e, CancellationToken ct = default)
    {
        if (!e.TryGetValue("Event", out var name)) return;
        var linked = e.GetValueOrDefault("Linkedid");
        var unique = e.GetValueOrDefault("Uniqueid");
        if (string.IsNullOrEmpty(linked)) return;

        lock (_lock)
        {
            _calls.TryGetValue(linked, out var call);
            switch (name)
            {
                case "Newchannel" when call is null && unique == linked
                    && options.InboundContexts.Contains(e.GetValueOrDefault("Context"), StringComparer.OrdinalIgnoreCase):
                    call = new Call { InboundChannel = e.GetValueOrDefault("Channel") ?? "", Phone = CallerId(e) };
                    _calls[linked] = call;
                    var started = call;
                    Queue(started, async () =>
                    {
                        if (options.DebounceMs > 0) await Task.Delay(options.DebounceMs, ct);
                        string[] ringing;
                        lock (_lock) { ringing = [.. started.Ringing]; started.IncomingSent = true; }
                        started.CallId = await api.IncomingAsync(started.Phone, ringing, ct);
                        log.LogInformation("Call {Linkedid} from {Phone} → call {CallId}, ringing {Ext}",
                            linked, started.Phone ?? "hidden", started.CallId, string.Join(",", ringing));
                    });
                    break;

                case "DialBegin" when call is not null:
                    if (Extension(e.GetValueOrDefault("DestChannel")) is { } ext && call.Ringing.Add(ext) && call.IncomingSent)
                        Queue(call, async () => { if (call.CallId is { } id) await api.RingingAsync(id, [ext], ct); });
                    break;

                case "BridgeEnter" or "AgentConnect" when call is not null && !call.Answered:
                    var channel = name == "AgentConnect"
                        ? e.GetValueOrDefault("Interface") ?? e.GetValueOrDefault("DestChannel")
                        : e.GetValueOrDefault("Channel");
                    if (channel is null || channel == call.InboundChannel || unique == linked && name == "BridgeEnter") break;
                    if (Extension(channel) is not { } answeredBy) break;
                    call.Answered = true;
                    Queue(call, async () => { if (call.CallId is { } id) await api.AnsweredAsync(id, answeredBy, ct); });
                    break;

                case "Hangup" when call is not null && unique == linked:
                    _calls.Remove(linked);
                    var ended = call;
                    Queue(ended, async () => { if (ended.CallId is { } id) await api.EndAsync(id, ended.Answered, ct); });
                    _finished.RemoveAll(t => t.IsCompleted);
                    _finished.Add(ended.Pending);
                    break;
            }
        }
    }

    /// <summary>Drops calls in progress (connection to Asterisk lost: their hangups will never arrive).</summary>
    public void Reset()
    {
        lock (_lock) _calls.Clear();
    }

    private void Queue(Call call, Func<Task> work)
    {
        call.Pending = call.Pending.ContinueWith(async _ =>
        {
            try { await work(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { log.LogError(ex, "Call API request failed"); }
        }, TaskScheduler.Default).Unwrap();
    }

    private static string? CallerId(IReadOnlyDictionary<string, string> e)
    {
        var num = e.GetValueOrDefault("CallerIDNum");
        return string.IsNullOrWhiteSpace(num) || num.Equals("<unknown>", StringComparison.OrdinalIgnoreCase)
            || num.Equals("anonymous", StringComparison.OrdinalIgnoreCase) ? null : num;
    }

    /// <summary>
    /// Extension from a channel name: PJSIP/101-0000002a → 101, SIP/101-00000001 → 101, Local/101@from-queue-0001;2 → 101,
    /// interface PJSIP/101 → 101. Trunks (letters in the resource) are not extensions → null.
    /// </summary>
    public static string? Extension(string? channel)
    {
        if (string.IsNullOrWhiteSpace(channel)) return null;
        var slash = channel.IndexOf('/');
        if (slash < 0) return null;
        var resource = channel[(slash + 1)..];
        var at = resource.IndexOf('@');
        if (at >= 0) resource = resource[..at];
        else
        {
            var dash = resource.LastIndexOf('-');
            if (dash > 0) resource = resource[..dash];
        }
        return resource.Length is > 0 and <= 20 && resource.All(char.IsDigit) ? resource : null;
    }
}
