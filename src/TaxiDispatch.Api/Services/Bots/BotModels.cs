using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>One message from a customer, the same for every platform (each channel parses its own webhook into this).</summary>
/// <param name="ChatId">The platform's id of the chat / user we answer to.</param>
/// <param name="Text">Typed text, or the label / payload of a keyboard button that was tapped.</param>
/// <param name="Location">A shared location.</param>
/// <param name="Phone">The customer's own phone number (WhatsApp always; Telegram / Viber after "Share phone number").</param>
/// <param name="Data">Payload of a tapped button (Telegram callback data, WhatsApp reply id).</param>
/// <param name="Language">The app's language code when the platform tells it (Telegram, Viber).</param>
public record ChatIncoming(ChatChannel Channel, string ChatId, string? Name, string? Text = null, GeoPoint? Location = null,
    string? Phone = null, string? Data = null, string? Language = null);

/// <summary>A button under a bot message. Data comes back when it is tapped (the label on keyboards that only send text).</summary>
public record ChatButton(string Text, string Data);

/// <summary>A special keyboard the customer needs to answer: share the phone number or the location.</summary>
public enum ChatAsk { None, Phone, Location }

/// <summary>One bot message: text, optional buttons, optional phone / location request; Language for labels the channel adds.</summary>
public record ChatReply(string Text, IReadOnlyList<ChatButton>? Buttons = null, ChatAsk Ask = ChatAsk.None, string Language = "en");

/// <summary>A chat bot's settings with the secrets decrypted (only inside the server).</summary>
public record ChatBotConfig(ChatChannel Channel, bool Enabled, string? Token, string? WebhookSecret, string? PhoneNumberId,
    string? AppSecret, string? BotName)
{
    public bool Ready => Enabled && !string.IsNullOrEmpty(Token);
}

/// <summary>A place in the order being put together.</summary>
public record ChatPlace(string Address, double Lat, double Lng);

/// <summary>The order being put together in a chat (chat_sessions.draft, json).</summary>
public class ChatDraft
{
    public ChatPlace? Pickup { get; set; }
    public ChatPlace? Destination { get; set; }

    /// <summary>True once the customer chose "Skip" for the destination.</summary>
    public bool NoDestination { get; set; }

    /// <summary>The places offered as buttons in the last message (matches or last pickups), chosen by "pick:n".</summary>
    public List<ChatPlace> Choices { get; set; } = [];

    /// <summary>Buttons of the last message: a tapped keyboard sends only its label on some platforms.</summary>
    public List<ChatButton> Buttons { get; set; } = [];

    /// <summary>What the last question was ("pickup", "destination", "confirm"), so a typed text is read as its answer.</summary>
    public string? Asked { get; set; }

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Sends bot messages on one platform and registers its webhook.</summary>
public interface IChatChannel
{
    ChatChannel Channel { get; }
    Task SendAsync(ChatBotConfig bot, string chatId, ChatReply reply, CancellationToken ct = default);

    /// <summary>Registers the webhook (Telegram / Viber) and returns the bot's name; WhatsApp only checks the token.</summary>
    Task<string?> ConnectAsync(ChatBotConfig bot, string? webhookUrl, CancellationToken ct = default);
}

/// <summary>A platform refused a request (bad token, bad webhook URL…); the message is shown to the admin.</summary>
public class ChatPlatformException(string message) : Exception(message);
