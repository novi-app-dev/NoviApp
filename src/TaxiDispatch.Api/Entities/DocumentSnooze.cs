namespace TaxiDispatch.Api.Entities;

/// <summary>
/// A user hid one document warning (header "documents" list) until <see cref="Until"/>. Per user; only that exact
/// document (type + number) — a renewed document with a new number warns again.
/// </summary>
public class DocumentSnooze
{
    public int Id { get; set; }
    public int UserId { get; set; }

    /// <summary>Driver or Vehicle.</summary>
    public string OwnerKind { get; set; } = null!;
    public int OwnerId { get; set; }
    public string DocumentType { get; set; } = null!;
    public string DocumentNumber { get; set; } = null!;

    public DateTime Until { get; set; }
    public DateTime CreatedAt { get; set; }
}
