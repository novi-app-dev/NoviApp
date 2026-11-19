namespace TaxiDispatch.Api.Entities;

public enum CompanyType
{
    Internal,
    External
}

public class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = null!;
    public string? ShortName { get; set; }

    /// <summary>Hotel, hospital, restaurant...</summary>
    public string? Category { get; set; }

    public CompanyType CompanyType { get; set; } = CompanyType.External;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? PostCode { get; set; }

    /// <summary>Tax number (davčna številka).</summary>
    public string? TaxId { get; set; }

    /// <summary>True = pays at the end of the month.</summary>
    public bool DelayedPayment { get; set; }

    public int? DefaultPaymentTypeId { get; set; }
    public PaymentType? DefaultPaymentType { get; set; }

    public int? DefaultTariffId { get; set; }
    public Tariff? DefaultTariff { get; set; }

    /// <summary>0 - 100, NULL or 0 = no discount.</summary>
    public decimal? DiscountPercent { get; set; } = 0;

    /// <summary>Passenger must sign for the ride.</summary>
    public bool SignatureRequired { get; set; }

    public bool TaxableEntity { get; set; }

    /// <summary>Required when <see cref="TaxableEntity"/> is true.</summary>
    public decimal? DefaultTaxRate { get; set; }

    public string? Notes { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<CompanyCategory> Categories { get; set; } = [];
}
