namespace TaxiDispatch.Api.Entities;

/// <summary>
/// A customer's rating of a ride, given from the link in the ride-end email (one per email: the company and the app
/// user may each rate the same ride). 1–5 stars + optional comment; can be changed while the link is valid (7 days).
/// </summary>
public class RideRating
{
    public const int MaxComment = 1000;
    public const int MinStars = 1;
    public const int MaxStars = 5;

    /// <summary>1–2 stars: supervisors get an alert, the dashboard lists it.</summary>
    public const int LowStars = 2;

    public long Id { get; set; }

    /// <summary>No foreign key: rides are moved to the history database.</summary>
    public long RideId { get; set; }

    /// <summary>The email whose link was used (unique); SET NULL when the email row is gone.</summary>
    public long? RideEmailId { get; set; }
    public RideEmail? RideEmail { get; set; }

    /// <summary>Rated in a chat bot (stars buttons after the ride); one per ride and chat. SET NULL when the chat is gone.</summary>
    public long? ChatSessionId { get; set; }
    public ChatSession? ChatSession { get; set; }

    /// <summary>The ride's driver when it was rated (driver average in admin Drivers).</summary>
    public int? DriverId { get; set; }
    public Driver? Driver { get; set; }

    public short Stars { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
