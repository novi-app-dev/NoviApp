namespace TaxiDispatch.Api.Entities;

public class PhoneNumber
{
    public int Id { get; set; }

    /// <summary>E.164, e.g. +38641123456. Unique.</summary>
    public string Phone { get; set; } = null!;

    /// <summary>Owner is a client OR a company OR nobody (unknown caller).</summary>
    public int? ClientId { get; set; }
    public Client? Client { get; set; }

    public int? CompanyId { get; set; }
    public Company? Company { get; set; }

    /// <summary>"Reception", "Night desk"...</summary>
    public string? Label { get; set; }

    // Lifetime statistics, kept after old calls are deleted.
    public int CallCount { get; set; }
    public int SuccessCount { get; set; }
    public DateTime? FirstCallAt { get; set; }
    public DateTime? LastCallAt { get; set; }

    /// <summary>NULL = added automatically by an incoming call.</summary>
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Last manual edit only; counter updates don't touch these.</summary>
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
