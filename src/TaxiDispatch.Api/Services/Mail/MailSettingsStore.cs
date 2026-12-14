using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Mail;

/// <summary>
/// The mail settings in use and where they come from: "settings" (admin) or "server" (configuration).
/// Provider Sendgrid sends with ApiKey through SendGrid's Web API (Options.From = sender); Smtp uses Options.
/// </summary>
public record EffectiveSmtp(SmtpOptions Options, string Source, MailProvider Provider = MailProvider.Smtp, string? ApiKey = null)
{
    public bool Enabled => Provider == MailProvider.Sendgrid
        ? !string.IsNullOrWhiteSpace(ApiKey)
        : !string.IsNullOrWhiteSpace(Options.Host);
}

/// <summary>
/// The mail service to use: the admin's mail_settings row when it is SendGrid or its host is filled in, else the server configuration
/// (Smtp:*). Cached until <see cref="Invalidate"/> (called after every save). Also encrypts / decrypts the stored password and API key.
/// </summary>
public class MailSettingsStore(IServiceScopeFactory scopes, IDataProtectionProvider protection, IOptions<SmtpOptions> config,
    ILogger<MailSettingsStore> log)
{
    public const string SourceSettings = "settings";
    public const string SourceServer = "server";

    private readonly IDataProtector _protector = protection.CreateProtector("TaxiDispatch.MailSettings");
    private volatile EffectiveSmtp? _cached;

    public void Invalidate() => _cached = null;

    public async Task<EffectiveSmtp> CurrentAsync(CancellationToken ct = default)
    {
        if (_cached is { } cached) return cached;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
        var row = await db.MailSetup.AsNoTracking().FirstOrDefaultAsync(ct);
        var server = config.Value;
        EffectiveSmtp result;
        if (row is { Provider: MailProvider.Sendgrid })
            result = new EffectiveSmtp(new SmtpOptions
            {
                From = row.FromAddress, FromName = server.FromName, TimeoutSeconds = server.TimeoutSeconds,
            }, SourceSettings, MailProvider.Sendgrid, Unprotect(row.ApiKey));
        else if (row is { Host: { Length: > 0 } host })
            result = new EffectiveSmtp(new SmtpOptions
            {
                Host = host, Port = row.Port, Security = row.Security.ToString(), User = row.UserName,
                Password = Unprotect(row.Password), From = row.FromAddress, FromName = server.FromName,
                TimeoutSeconds = server.TimeoutSeconds,
            }, SourceSettings);
        else result = new EffectiveSmtp(server, SourceServer);
        _cached = result;
        return result;
    }

    public string Protect(string password) => _protector.Protect(password);

    /// <summary>Null when there is none or it can't be read any more (keys lost): the server then refuses the login.</summary>
    public string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try
        {
            return _protector.Unprotect(stored);
        }
        catch (CryptographicException e)
        {
            log.LogError(e, "The saved mail server password can't be decrypted (keys lost?): enter it again in System settings");
            return null;
        }
    }
}
