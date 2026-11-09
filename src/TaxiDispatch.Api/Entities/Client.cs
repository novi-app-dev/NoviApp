namespace TaxiDispatch.Api.Entities;

public class Client
{
    public int Id { get; set; }
    public string Name { get; set; } = null!;

    /// <summary>Optional: the person belongs to a company.</summary>
    public int? CompanyId { get; set; }
    public Company? Company { get; set; }

    public string? Address { get; set; }
    public string? Notes { get; set; }
    public bool IsVip { get; set; }
    public bool IsBlocked { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
