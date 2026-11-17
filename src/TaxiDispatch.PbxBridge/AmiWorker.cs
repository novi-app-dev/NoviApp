using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Options;

namespace TaxiDispatch.PbxBridge;

/// <summary>
/// Keeps a connection to Asterisk's manager interface (AMI, TCP 5038), logs in with Ami:User / Ami:Secret
/// (events call + agent only) and hands every event to <see cref="CallTracker"/>. Reconnects with backoff (1 s → 60 s).
/// </summary>
public sealed class AmiWorker(IOptions<AmiOptions> options, CallTracker tracker, ILogger<AmiWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var o = options.Value;
        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(o, ct, () => delay = TimeSpan.FromSeconds(1));
                log.LogWarning("Asterisk closed the AMI connection");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogWarning("AMI {Host}:{Port}: {Error}", o.Host, o.Port, ex.Message);
            }
            tracker.Reset();
            await Task.Delay(delay, ct).ContinueWith(_ => { }, CancellationToken.None);
            delay = TimeSpan.FromSeconds(Math.Min(60, delay.TotalSeconds * 2));
        }
        await tracker.WhenIdle();
    }

    /// <summary>One connection: connect, log in, read events until the server closes it.</summary>
    internal async Task RunOnceAsync(AmiOptions o, CancellationToken ct, Action onLoggedIn)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(o.Host, o.Port, ct);
        await using var stream = tcp.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\r\n" };

        await writer.WriteAsync(AmiParser.Format(
            ("Action", "Login"), ("Username", o.User), ("Secret", o.Secret), ("Events", "call,agent"), ("ActionID", "login")));

        var parser = new AmiParser();
        var loggedIn = false;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (parser.Feed(line) is not { } msg) continue;
            if (!loggedIn && msg.GetValueOrDefault("ActionID") == "login")
            {
                if (!string.Equals(msg.GetValueOrDefault("Response"), "Success", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"AMI login failed: {msg.GetValueOrDefault("Message")}");
                loggedIn = true;
                onLoggedIn();
                log.LogInformation("Connected to Asterisk AMI at {Host}:{Port}", o.Host, o.Port);
                continue;
            }
            tracker.Handle(msg, ct);
        }
    }
}
