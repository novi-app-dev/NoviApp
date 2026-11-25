namespace TaxiDispatch.Api.Entities;

public enum MessageDirection
{
    /// <summary>Dispatcher → driver (sent_by_id = the user).</summary>
    ToDriver,

    /// <summary>Driver → dispatchers (sent from the driver API).</summary>
    FromDriver
}

/// <summary>
/// One text message between the call center and a driver (one conversation per driver, user's choice). Messages to a
/// driver are read by the driver (read_at from the driver API); messages from a driver are read by any dispatcher
/// (read_at + read_by_id when a dispatcher opens the conversation). Kept forever.
/// </summary>
public class DriverMessage
{
    public const int MaxLength = 500;

    public long Id { get; set; }
    public int DriverId { get; set; }
    public Driver Driver { get; set; } = null!;

    public MessageDirection Direction { get; set; }
    public string Text { get; set; } = null!;

    /// <summary>Dispatcher who sent it (to_driver only).</summary>
    public int? SentById { get; set; }
    public User? SentBy { get; set; }
    public DateTime SentAt { get; set; }

    /// <summary>When the other side read it (driver for to_driver, any dispatcher for from_driver).</summary>
    public DateTime? ReadAt { get; set; }

    /// <summary>Dispatcher who read a driver's message.</summary>
    public int? ReadById { get; set; }

    /// <summary>Ride the message is about (sent from ride details); SET NULL when the ride is archived.</summary>
    public long? RideId { get; set; }

    /// <summary>Copy of a message to many drivers (one row per driver, so each driver reads it on their own).</summary>
    public long? BroadcastId { get; set; }
}

/// <summary>Who a message to many drivers went to (user's request: all drivers or only those working now).</summary>
public enum BroadcastAudience
{
    /// <summary>Every active driver account.</summary>
    All,

    /// <summary>Drivers of the cars online in the live car feed when it was sent.</summary>
    Working
}

/// <summary>
/// A message the call center sent to many drivers at once. Each driver gets their own driver_messages row
/// (broadcast_id = this); the call center's conversation list leaves those rows out and shows the broadcasts instead.
/// </summary>
public class MessageBroadcast
{
    public long Id { get; set; }
    public BroadcastAudience Audience { get; set; }
    public string Text { get; set; } = null!;
    public int SentById { get; set; }
    public User SentBy { get; set; } = null!;
    public DateTime SentAt { get; set; }

    /// <summary>Number of drivers it went to.</summary>
    public int Recipients { get; set; }
}

/// <summary>Who a predefined message is for (user's request: one list per side).</summary>
public enum CannedAudience
{
    /// <summary>Quick buttons in the call center's messages panel ("Call the dispatcher").</summary>
    Dispatcher,

    /// <summary>Quick replies in the driver app ("On my way").</summary>
    Driver
}

/// <summary>Predefined message sent with one click instead of typing. Admin keeps one list per audience.</summary>
public class CannedMessage
{
    public int Id { get; set; }
    public CannedAudience Audience { get; set; }
    public string Text { get; set; } = null!;
    public int Position { get; set; }
}
