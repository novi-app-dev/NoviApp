namespace TaxiDispatch.Api.Entities;

/// <summary>Only the last month of calls is kept (see CallRetentionService).</summary>
public class Call
{
    public long Id { get; set; }

    public int PhoneNumberId { get; set; }
    public PhoneNumber PhoneNumber { get; set; } = null!;

    /// <summary>Call came in / started ringing.</summary>
    public DateTime CallAt { get; set; }

    /// <summary>NULL = missed / not answered.</summary>
    public DateTime? AnsweredAt { get; set; }

    public DateTime? EndedAt { get; set; }

    /// <summary>Dispatcher who picked up.</summary>
    public int? AnsweredById { get; set; }

    public bool IsSuccessful { get; set; }
}
