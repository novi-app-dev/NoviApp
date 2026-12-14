using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// Reads the chat bots' settings (chat_bots) with the token / app secret decrypted, and encrypts new ones.
/// Same Data Protection keys as the mail settings; a key that can't be decrypted any more counts as missing.
/// </summary>
public class ChatBotStore(TaxiDbContext db, IDataProtectionProvider protection, IConfiguration config, ILogger<ChatBotStore> log)
{
    private readonly IDataProtector _protector = protection.CreateProtector("TaxiDispatch.ChatBots");

    public string Protect(string value) => _protector.Protect(value);

    private string? Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        try { return _protector.Unprotect(value); }
        catch (CryptographicException e)
        {
            log.LogWarning(e, "A chat bot secret can't be decrypted (Data Protection keys changed?)");
            return null;
        }
    }

    public ChatBotConfig ToConfig(ChatBot b) =>
        new(b.Channel, b.Enabled, Unprotect(b.Token), b.WebhookSecret, b.PhoneNumberId, Unprotect(b.AppSecret), b.BotName);

    public async Task<ChatBotConfig?> GetAsync(ChatChannel channel, CancellationToken ct = default) =>
        await db.ChatBots.AsNoTracking().FirstOrDefaultAsync(b => b.Channel == channel, ct) is { } b ? ToConfig(b) : null;

    /// <summary>A new random webhook secret (URL-safe).</summary>
    public static string NewSecret() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>App:PublicUrl without the trailing slash; null when not set.</summary>
    public string? PublicUrl => config["App:PublicUrl"] is { Length: > 0 } url ? url.TrimEnd('/') : null;

    /// <summary>The webhook address the platform calls (needs a public HTTPS App:PublicUrl; null otherwise).</summary>
    public string? WebhookUrl(ChatChannel channel, string? secret)
    {
        if (PublicUrl is not { } url || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        return channel switch
        {
            ChatChannel.Telegram => $"{url}/api/bots/telegram/{secret}",
            ChatChannel.Viber => $"{url}/api/bots/viber/{secret}",
            ChatChannel.Whatsapp => $"{url}/api/bots/whatsapp",
            _ => null,
        };
    }

    /// <summary>Telegram reads messages by polling (getUpdates) when there is no public HTTPS address for a webhook.</summary>
    public bool TelegramPolls => WebhookUrl(ChatChannel.Telegram, "x") is null;
}
