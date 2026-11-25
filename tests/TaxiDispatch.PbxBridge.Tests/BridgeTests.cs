using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace TaxiDispatch.PbxBridge.Tests;

/// <summary>Records what the bridge would send to the API.</summary>
internal sealed class FakeApi : IDispatchApi
{
    public readonly List<string> Calls = [];
    private long _next = 100;

    public Task<long?> IncomingAsync(string? phone, IReadOnlyCollection<string> extensions, CancellationToken ct)
    {
        lock (Calls) Calls.Add($"incoming {phone ?? "hidden"} [{string.Join(",", extensions.Order())}]");
        return Task.FromResult<long?>(Interlocked.Increment(ref _next));
    }

    public Task RingingAsync(long callId, IReadOnlyCollection<string> extensions, CancellationToken ct)
    {
        lock (Calls) Calls.Add($"ringing {callId} [{string.Join(",", extensions)}]");
        return Task.CompletedTask;
    }

    public Task AnsweredAsync(long callId, string extension, CancellationToken ct)
    {
        lock (Calls) Calls.Add($"answered {callId} {extension}");
        return Task.CompletedTask;
    }

    public Task EndAsync(long callId, bool isSuccessful, CancellationToken ct)
    {
        lock (Calls) Calls.Add($"end {callId} {(isSuccessful ? "ok" : "missed")}");
        return Task.CompletedTask;
    }
}

public class AmiParserTests
{
    [Fact]
    public void Parses_messages_and_skips_the_greeting()
    {
        var p = new AmiParser();
        Assert.Null(p.Feed("Asterisk Call Manager/7.0.3"));
        Assert.Null(p.Feed("Event: Newchannel"));
        Assert.Null(p.Feed("CallerIDNum: 041123456"));
        Assert.Null(p.Feed("Context: from-pstn"));
        var msg = p.Feed("");

        Assert.NotNull(msg);
        Assert.Equal("Newchannel", msg["event"]);
        Assert.Equal("041123456", msg["CallerIDNum"]);
        Assert.Null(p.Feed("")); // empty line between messages
    }

    [Fact]
    public void Formats_actions()
    {
        Assert.Equal("Action: Login\r\nUsername: u\r\n\r\n", AmiParser.Format(("Action", "Login"), ("Username", "u")));
    }

    [Theory]
    [InlineData("PJSIP/101-0000002a", "101")]
    [InlineData("SIP/2001-00000001", "2001")]
    [InlineData("Local/105@from-queue-00000012;2", "105")]
    [InlineData("PJSIP/101", "101")]
    [InlineData("PJSIP/telekom-00000003", null)]
    [InlineData("Local/s@macro-dial;1", null)]
    [InlineData(null, null)]
    public void Extension_from_channel(string? channel, string? expected) =>
        Assert.Equal(expected, CallTracker.Extension(channel));
}

public class CallTrackerTests
{
    private static Dictionary<string, string> Ev(string name, params (string K, string V)[] f)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Event"] = name };
        foreach (var (k, v) in f) d[k] = v;
        return d;
    }

    private const string Trunk = "PJSIP/telekom-00000001";

    private static (CallTracker Tracker, FakeApi Api) Create(int debounceMs = 0)
    {
        var api = new FakeApi();
        return (new CallTracker(api, new AmiOptions { DebounceMs = debounceMs }, NullLogger<CallTracker>.Instance), api);
    }

    private static Dictionary<string, string> Inbound(string id, string phone) =>
        Ev("Newchannel", ("Channel", Trunk), ("Context", "from-pstn"), ("CallerIDNum", phone), ("Uniqueid", id), ("Linkedid", id));

    [Fact]
    public async Task Ring_group_call_answered_on_102()
    {
        var (t, api) = Create(debounceMs: 200);
        t.Handle(Inbound("1.1", "041123456"));
        t.Handle(Ev("DialBegin", ("DestChannel", "PJSIP/101-00000002"), ("Uniqueid", "1.1"), ("Linkedid", "1.1")));
        t.Handle(Ev("DialBegin", ("DestChannel", "PJSIP/102-00000003"), ("Uniqueid", "1.1"), ("Linkedid", "1.1")));
        // 103 must ring after the debounced "incoming" went out; wait for it instead of a fixed delay (slow CI runners)
        for (var i = 0; i < 100 && api.Calls.Count == 0; i++) await Task.Delay(50);
        t.Handle(Ev("DialBegin", ("DestChannel", "PJSIP/103-00000004"), ("Uniqueid", "1.1"), ("Linkedid", "1.1")));
        t.Handle(Ev("BridgeEnter", ("Channel", Trunk), ("Uniqueid", "1.1"), ("Linkedid", "1.1")));
        t.Handle(Ev("BridgeEnter", ("Channel", "PJSIP/102-00000003"), ("Uniqueid", "1.3"), ("Linkedid", "1.1")));
        t.Handle(Ev("BridgeEnter", ("Channel", "PJSIP/102-00000003"), ("Uniqueid", "1.3"), ("Linkedid", "1.1"))); // once only
        t.Handle(Ev("Hangup", ("Channel", "PJSIP/102-00000003"), ("Uniqueid", "1.3"), ("Linkedid", "1.1")));
        t.Handle(Ev("Hangup", ("Channel", Trunk), ("Uniqueid", "1.1"), ("Linkedid", "1.1")));
        await t.WhenIdle();

        Assert.Equal(["incoming 041123456 [101,102]", "ringing 101 [103]", "answered 101 102", "end 101 ok"], api.Calls);
        Assert.Equal(0, t.ActiveCalls);
    }

    [Fact]
    public async Task Missed_call_from_hidden_number()
    {
        var (t, api) = Create();
        t.Handle(Inbound("2.1", "<unknown>"));
        t.Handle(Ev("Hangup", ("Channel", Trunk), ("Uniqueid", "2.1"), ("Linkedid", "2.1")));
        await t.WhenIdle();

        Assert.Equal(["incoming hidden []", "end 101 missed"], api.Calls);
    }

    [Fact]
    public async Task Internal_and_outgoing_calls_are_ignored()
    {
        var (t, api) = Create();
        t.Handle(Ev("Newchannel", ("Channel", "PJSIP/101-00000009"), ("Context", "from-internal"), ("CallerIDNum", "101"),
            ("Uniqueid", "3.1"), ("Linkedid", "3.1")));
        t.Handle(Ev("Hangup", ("Channel", "PJSIP/101-00000009"), ("Uniqueid", "3.1"), ("Linkedid", "3.1")));
        await t.WhenIdle();

        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task Queue_agent_connect_counts_as_answer()
    {
        var (t, api) = Create();
        t.Handle(Inbound("4.1", "031999888"));
        t.Handle(Ev("AgentConnect", ("Interface", "Local/105@from-queue/n"), ("Uniqueid", "4.1"), ("Linkedid", "4.1")));
        t.Handle(Ev("Hangup", ("Channel", Trunk), ("Uniqueid", "4.1"), ("Linkedid", "4.1")));
        await t.WhenIdle();

        Assert.Equal(["incoming 031999888 []", "answered 101 105", "end 101 ok"], api.Calls);
    }
}

public class AmiWorkerTests
{
    /// <summary>A minimal fake Asterisk: greeting, login reply, then one call's events.</summary>
    [Fact]
    public async Task Logs_in_and_reports_a_call_from_the_socket()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string? login = null;

        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            await using var writer = new StreamWriter(stream) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("Asterisk Call Manager/7.0.3");
            var sb = new StringBuilder();
            while (await reader.ReadLineAsync() is { Length: > 0 } line) sb.AppendLine(line);
            login = sb.ToString();
            await writer.WriteAsync("Response: Success\r\nActionID: login\r\nMessage: Authentication accepted\r\n\r\n");
            await writer.WriteAsync("Event: Newchannel\r\nChannel: PJSIP/trunk-1\r\nContext: from-trunk\r\nCallerIDNum: 040111222\r\nUniqueid: 9.1\r\nLinkedid: 9.1\r\n\r\n");
            await writer.WriteAsync("Event: BridgeEnter\r\nChannel: PJSIP/201-2\r\nUniqueid: 9.2\r\nLinkedid: 9.1\r\n\r\n");
            await writer.WriteAsync("Event: Hangup\r\nChannel: PJSIP/trunk-1\r\nUniqueid: 9.1\r\nLinkedid: 9.1\r\n\r\n");
        });

        var api = new FakeApi();
        var options = new AmiOptions { Host = "127.0.0.1", Port = port, User = "taxi", Secret = "s3cret", DebounceMs = 0 };
        var tracker = new CallTracker(api, options, NullLogger<CallTracker>.Instance);
        var worker = new AmiWorker(Options.Create(options), tracker, NullLogger<AmiWorker>.Instance);
        var loggedIn = false;

        await worker.RunOnceAsync(options, CancellationToken.None, () => loggedIn = true); // returns when the server closes
        await server;
        await tracker.WhenIdle();
        listener.Stop();

        Assert.True(loggedIn);
        Assert.Contains("Username: taxi", login);
        Assert.Contains("Secret: s3cret", login);
        Assert.Contains("Events: call,agent", login);
        Assert.Equal(["incoming 040111222 []", "answered 101 201", "end 101 ok"], api.Calls);
    }

    [Fact]
    public async Task Failed_login_throws()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream);
            await using var writer = new StreamWriter(stream) { NewLine = "\r\n", AutoFlush = true };
            while (await reader.ReadLineAsync() is { Length: > 0 }) { }
            await writer.WriteAsync("Response: Error\r\nActionID: login\r\nMessage: Authentication failed\r\n\r\n");
            await Task.Delay(200);
        });
        var options = new AmiOptions { Host = "127.0.0.1", Port = port, User = "x", Secret = "wrong" };
        var worker = new AmiWorker(Options.Create(options),
            new CallTracker(new FakeApi(), options, NullLogger<CallTracker>.Instance), NullLogger<AmiWorker>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => worker.RunOnceAsync(options, CancellationToken.None, () => { }));
        Assert.Contains("Authentication failed", ex.Message);
        await server;
        listener.Stop();
    }
}
