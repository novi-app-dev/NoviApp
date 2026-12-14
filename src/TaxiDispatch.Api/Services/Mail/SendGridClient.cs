using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MimeKit;

namespace TaxiDispatch.Api.Services.Mail;

/// <summary>Config section "SendGrid". BaseUrl: https://api.eu.sendgrid.com for EU-region accounts.</summary>
public class SendGridOptions
{
    public const string Section = "SendGrid";

    public string BaseUrl { get; set; } = "https://api.sendgrid.com";
}

/// <summary>
/// Sends one mail through SendGrid's Web API v3 (POST /v3/mail/send, user's choice over the SMTP relay).
/// 202 = accepted. 400 / 413 = the mail itself is wrong (bad address, too big) → <see cref="PermanentMailException"/>;
/// anything else (bad key, sender not verified, rate limit, SendGrid down) → normal failure, tried again later.
/// </summary>
public class SendGridClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task SendAsync(OutgoingMail mail, string from, string? fromName, string apiKey, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "v3/mail/send")
        {
            Content = JsonContent.Create(Body(mail, from, fromName), options: Json),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        using var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return;

        var text = await response.Content.ReadAsStringAsync(ct);
        var message = $"SendGrid {(int)response.StatusCode}: {Errors(text) ?? response.ReasonPhrase}";
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
            throw new PermanentMailException(message);
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    /// <summary>The JSON body (public for tests). Addresses are checked like for SMTP.</summary>
    public static SendGridMail Body(OutgoingMail mail, string from, string? fromName)
    {
        var to = new List<SendGridAddress>();
        foreach (var address in SmtpSender.SplitAddresses(mail.To))
        {
            if (!MailboxAddress.TryParse(address, out var box) || !box.Address.Contains('@'))
                throw new PermanentMailException($"Not a valid email address: {address}");
            to.Add(new SendGridAddress(box.Address, string.IsNullOrEmpty(box.Name) ? null : box.Name));
        }
        if (to.Count == 0) throw new PermanentMailException("No email address");

        SendGridAddress? replyTo = null;
        if (!string.IsNullOrWhiteSpace(mail.ReplyTo) && MailboxAddress.TryParse(mail.ReplyTo.Trim(), out var reply))
            replyTo = new SendGridAddress(reply.Address, string.IsNullOrEmpty(reply.Name) ? null : reply.Name);

        var name = string.IsNullOrWhiteSpace(fromName) ? mail.FromName : fromName;
        return new SendGridMail(
            [new SendGridPersonalization(to)],
            new SendGridAddress(from.Trim(), string.IsNullOrWhiteSpace(name) ? null : name),
            replyTo,
            mail.Subject,
            // SendGrid wants text/plain before text/html
            new[] { new SendGridContent("text/plain", mail.Text), new SendGridContent("text/html", mail.Html) }
                .Where(c => !string.IsNullOrEmpty(c.Value)).ToList(), // empty parts are refused
            mail.Attachments.Count == 0 ? null : mail.Attachments.Select(a => new SendGridAttachment(
                Convert.ToBase64String(a.Data), a.FileName, a.ContentType,
                a.ContentId is null ? "attachment" : "inline", a.ContentId)).ToList());
    }

    /// <summary>SendGrid's error texts: {"errors":[{"message":"…","field":"…"}]}.</summary>
    private static string? Errors(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("errors", out var errors) || errors.ValueKind != JsonValueKind.Array) return null;
            var texts = errors.EnumerateArray()
                .Select(e => e.TryGetProperty("message", out var m) ? m.GetString() : null)
                .Where(m => !string.IsNullOrWhiteSpace(m)).ToList();
            return texts.Count == 0 ? null : string.Join("; ", texts);
        }
        catch (JsonException)
        {
            return string.IsNullOrWhiteSpace(body) ? null : body[..Math.Min(body.Length, 300)];
        }
    }
}

public record SendGridMail(List<SendGridPersonalization> Personalizations, SendGridAddress From, SendGridAddress? ReplyTo,
    string Subject, List<SendGridContent> Content, List<SendGridAttachment>? Attachments);

public record SendGridPersonalization(List<SendGridAddress> To);

public record SendGridAddress(string Email, string? Name = null);

public record SendGridContent(string Type, string Value);

public record SendGridAttachment(string Content, string Filename, string Type, string Disposition, string? ContentId);
