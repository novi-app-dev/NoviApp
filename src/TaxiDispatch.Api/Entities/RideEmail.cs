namespace TaxiDispatch.Api.Entities;

public enum RideEmailStatus
{
    /// <summary>Waiting to be sent (or to be tried again at NextAttemptAt).</summary>
    Pending,
    Sent,

    /// <summary>Gave up after RideEmailService.MaxAttempts tries; LastError says why.</summary>
    Failed
}

/// <summary>
/// The ride-end email to the company (outbox): a row is added when a ride is completed for a company with an email
/// address (or when a dispatcher sends it again), and Services/Mail/RideEmailService sends it in the background, so
/// completing a ride never waits for the mail server. ride_id has no foreign key: rides are archived.
/// </summary>
public class RideEmail
{
    public const int MaxErrorLength = 500;

    public long Id { get; set; }
    public long RideId { get; set; }

    public int? CompanyId { get; set; }
    public Company? Company { get; set; }

    /// <summary>Set when the mail was for the ride's app user (then CompanyId is NULL).</summary>
    public int? MobileUserId { get; set; }
    public MobileUser? MobileUser { get; set; }

    /// <summary>The recipient's email (company or app user) when the row was made.</summary>
    public string ToAddress { get; set; } = null!;

    /// <summary>en, sl, de or sr: the ride's mail language (sl when not chosen).</summary>
    public string Language { get; set; } = "sl";

    public RideEmailStatus Status { get; set; } = RideEmailStatus.Pending;
    public int Attempts { get; set; }

    /// <summary>A pending row is sent once this time has passed (later after each failed try).</summary>
    public DateTime NextAttemptAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>The invoice attached to the mail (issued by the mail when the ride had none).</summary>
    public int? InvoiceId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }

    /// <summary>Dispatcher who asked to send it again; NULL = sent automatically when the ride was completed.</summary>
    public int? CreatedById { get; set; }
}
