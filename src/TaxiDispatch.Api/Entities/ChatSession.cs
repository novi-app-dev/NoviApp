namespace TaxiDispatch.Api.Entities;

/// <summary>Where the conversation with a chat customer stands.</summary>
public enum ChatState
{
    /// <summary>Waiting for the customer's phone number (Telegram, Viber: "Share phone number").</summary>
    NeedPhone,
    NeedPickup,
    /// <summary>The bot listed several matches for a typed pickup address.</summary>
    PickPickup,
    NeedDestination,
    PickDestination,
    /// <summary>Summary shown, waiting for Order taxi / Change / Cancel.</summary>
    Confirm,
    /// <summary>A ride is ordered (RideId); status updates follow.</summary>
    Ride,
    /// <summary>The finished ride was rated; the next text is saved as the comment.</summary>
    RateComment,
}

/// <summary>
/// One customer chat with a bot (unique per channel + chat id). Holds the customer's phone, the order being put
/// together (Draft, json) and the ride it led to, so the status updates can be sent (ChatRideWatcher).
/// </summary>
public class ChatSession
{
    public const int MaxChatId = 100;

    public long Id { get; set; }
    public ChatChannel Channel { get; set; }

    /// <summary>The platform's chat / user id (Telegram chat id, WhatsApp wa_id, Viber user id).</summary>
    public string ChatId { get; set; } = null!;

    public string? DisplayName { get; set; }

    /// <summary>E.164; NULL until the customer shared it.</summary>
    public string? Phone { get; set; }
    public int? PhoneNumberId { get; set; }
    public PhoneNumber? PhoneNumber { get; set; }

    /// <summary>en / sl / de / sr.</summary>
    public string Language { get; set; } = "sl";

    public ChatState State { get; set; }

    /// <summary>The order being put together (Services/Bots/ChatDraft as json).</summary>
    public string? Draft { get; set; }

    /// <summary>The ride ordered from this chat (the latest); SET NULL when it is archived.</summary>
    public long? RideId { get; set; }
    public Ride? Ride { get; set; }

    /// <summary>The ride status the customer was last told about (snake_case), so each update goes out once.</summary>
    public string? LastStatusSent { get; set; }

    /// <summary>When "Your taxi is here" was sent (once per ride).</summary>
    public DateTime? ArrivedSentAt { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
