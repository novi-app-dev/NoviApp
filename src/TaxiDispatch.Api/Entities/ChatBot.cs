namespace TaxiDispatch.Api.Entities;

/// <summary>The chat platforms customers can order a taxi from (user's list; Signal is added later on the same core).</summary>
public enum ChatChannel
{
    Telegram,
    Whatsapp,
    Viber,
    Signal,
}

/// <summary>
/// The settings of one chat bot (one row per channel, edited in admin System settings → Chat bots).
/// Token and app secret are stored encrypted (ASP.NET Data Protection) and never sent out.
/// </summary>
public class ChatBot
{
    public ChatChannel Channel { get; set; }
    public bool Enabled { get; set; }

    /// <summary>Telegram bot token / WhatsApp access token / Viber auth token; encrypted, NULL = none.</summary>
    public string? Token { get; set; }

    /// <summary>Random part of the webhook URL (Telegram, Viber) and the WhatsApp verify token; made on the first save.</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>WhatsApp Cloud API: the phone number id the bot sends from.</summary>
    public string? PhoneNumberId { get; set; }

    /// <summary>WhatsApp: the Meta app secret that signs the webhooks (X-Hub-Signature-256); encrypted.</summary>
    public string? AppSecret { get; set; }

    /// <summary>The bot's name as the platform reports it (Telegram getMe, Viber get_account_info), shown in admin.</summary>
    public string? BotName { get; set; }

    /// <summary>Result of the last Connect (webhook registration) or receive error, shown in admin.</summary>
    public string? LastError { get; set; }

    public DateTime? UpdatedAt { get; set; }
    public int? UpdatedById { get; set; }
}
