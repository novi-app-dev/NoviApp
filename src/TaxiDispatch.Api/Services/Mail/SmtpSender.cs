using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Mail;

/// <summary>A file in a mail: an attachment, or an inline picture when ContentId is set (HTML refers to it as cid:…).</summary>
public record MailAttachment(string FileName, string ContentType, byte[] Data, string? ContentId = null);

/// <param name="To">Addresses; a value may hold several separated by , or ;.</param>
public record OutgoingMail(IReadOnlyList<string> To, string Subject, string Html, string Text,
    IReadOnlyList<MailAttachment> Attachments, string? FromName = null, string? ReplyTo = null);

/// <summary>The mail can never go out as it is (bad address…): no point in trying again.</summary>
public class PermanentMailException(string message, Exception? inner = null) : Exception(message, inner);

public interface ISmtpSender
{
    /// <summary>False when no mail server is set (admin settings and Smtp:Host empty): nothing is sent.</summary>
    Task<bool> EnabledAsync(CancellationToken ct = default);

    Task SendAsync(OutgoingMail mail, CancellationToken ct = default);
}

/// <summary>Config section "Smtp" (used while the admin's mail settings have no server). Empty Host = sending off.</summary>
public class SmtpOptions
{
    public const string Section = "Smtp";

    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? User { get; set; }
    public string? Password { get; set; }

    /// <summary>Sender address, e.g. noreply@taxi.si.</summary>
    public string? From { get; set; }

    /// <summary>Sender name; empty = the issuer name from the invoice settings.</summary>
    public string? FromName { get; set; }

    /// <summary>Auto (default: TLS when the server offers it), None, StartTls or SslOnConnect.</summary>
    public string Security { get; set; } = "Auto";

    public int TimeoutSeconds { get; set; } = 30;
}

/// <summary>
/// Sends mail with the service chosen in the settings: SMTP with MailKit (any mail server; Mailpit in Docker for
/// development) or SendGrid's Web API (<see cref="SendGridClient"/>).
/// </summary>
public class SmtpSender(MailSettingsStore settings, IHttpClientFactory httpClients) : ISmtpSender
{
    /// <summary>Named HttpClient for SendGrid (base address + timeout set in Program.cs).</summary>
    public const string SendGridClientName = "SendGrid";

    public async Task<bool> EnabledAsync(CancellationToken ct = default) => (await settings.CurrentAsync(ct)).Enabled;

    public async Task SendAsync(OutgoingMail mail, CancellationToken ct = default)
    {
        var current = await settings.CurrentAsync(ct);
        if (!current.Enabled) throw new InvalidOperationException("Email sending is not set up on the server");
        var o = current.Options;
        if (current.Provider == MailProvider.Sendgrid)
        {
            if (string.IsNullOrWhiteSpace(o.From)) throw new InvalidOperationException("SendGrid needs a sender address");
            await new SendGridClient(httpClients.CreateClient(SendGridClientName)).SendAsync(mail, o.From, o.FromName, current.ApiKey!, ct);
            return;
        }
        var message = Build(mail, o);

        using var client = new SmtpClient { Timeout = o.TimeoutSeconds * 1000 };
        var security = o.Security.ToLowerInvariant() switch
        {
            "none" => SecureSocketOptions.None,
            "starttls" => SecureSocketOptions.StartTls,
            "sslonconnect" or "ssl" => SecureSocketOptions.SslOnConnect,
            _ => SecureSocketOptions.Auto,
        };
        await client.ConnectAsync(o.Host!, o.Port, security, ct);
        if (!string.IsNullOrEmpty(o.User)) await client.AuthenticateAsync(o.User, o.Password ?? "", ct);
        try
        {
            await client.SendAsync(message, ct);
        }
        catch (SmtpCommandException e) when (e.ErrorCode is SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.SenderNotAccepted
                                             && (int)e.StatusCode >= 500)
        {
            throw new PermanentMailException(e.Message, e);
        }
        await client.DisconnectAsync(true, ct);
    }

    /// <summary>The MIME message (public for tests): HTML + text, inline pictures, attachments.</summary>
    public static MimeMessage Build(OutgoingMail mail, SmtpOptions o)
    {
        var message = new MimeMessage();
        var fromAddress = string.IsNullOrWhiteSpace(o.From) ? "noreply@localhost" : o.From.Trim();
        message.From.Add(new MailboxAddress(string.IsNullOrWhiteSpace(o.FromName) ? mail.FromName ?? "" : o.FromName, fromAddress));
        foreach (var address in SplitAddresses(mail.To))
        {
            if (!MailboxAddress.TryParse(address, out var to) || !to.Address.Contains('@'))
                throw new PermanentMailException($"Not a valid email address: {address}");
            message.To.Add(to);
        }
        if (message.To.Count == 0) throw new PermanentMailException("No email address");
        if (!string.IsNullOrWhiteSpace(mail.ReplyTo) && MailboxAddress.TryParse(mail.ReplyTo.Trim(), out var replyTo))
            message.ReplyTo.Add(replyTo);
        message.Subject = mail.Subject;

        var body = new BodyBuilder { HtmlBody = mail.Html, TextBody = mail.Text };
        foreach (var a in mail.Attachments)
        {
            var type = ContentType.Parse(a.ContentType);
            if (a.ContentId is { } cid) body.LinkedResources.Add(a.FileName, a.Data, type).ContentId = cid;
            else body.Attachments.Add(a.FileName, a.Data, type);
        }
        message.Body = body.ToMessageBody();
        return message;
    }

    /// <summary>"a@x.si; b@y.si, c@z.si" → three addresses.</summary>
    public static List<string> SplitAddresses(IEnumerable<string> values) =>
        values.SelectMany(v => v.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
