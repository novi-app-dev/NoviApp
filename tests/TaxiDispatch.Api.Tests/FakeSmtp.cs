using System.Collections.Concurrent;
using TaxiDispatch.Api.Services.Mail;

namespace TaxiDispatch.Api.Tests;

/// <summary>Mail server stand-in: keeps every mail; an address in FailFor makes sending to it throw that exception.</summary>
public class FakeSmtp : ISmtpSender
{
    public ConcurrentQueue<OutgoingMail> Sent { get; } = new();
    public ConcurrentDictionary<string, Exception> FailFor { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<bool> EnabledAsync(CancellationToken ct = default) => Task.FromResult(true);

    public Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
    {
        // builds the real MIME message too, so bad addresses fail here as they would on a real server
        SmtpSender.Build(mail, new SmtpOptions { From = "noreply@test.local" });
        foreach (var to in mail.To)
            if (FailFor.TryGetValue(to, out var error)) throw error;
        Sent.Enqueue(mail);
        return Task.CompletedTask;
    }

    public List<OutgoingMail> To(string address) => Sent.Where(m => m.To.Contains(address, StringComparer.OrdinalIgnoreCase)).ToList();
}
