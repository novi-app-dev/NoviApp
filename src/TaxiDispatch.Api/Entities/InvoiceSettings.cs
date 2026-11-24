namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Invoice header / footer data and rules (one row, id 1), edited in admin System settings → Invoices.
/// Copied into each invoice when it is issued (except the logo, which is printed as it is now).
/// </summary>
public class InvoiceSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public string? IssuerName { get; set; }
    public string? Address { get; set; }
    /// <summary>Post code and town, e.g. "1000 Ljubljana".</summary>
    public string? PostCity { get; set; }
    /// <summary>Davčna številka.</summary>
    public string? TaxId { get; set; }
    /// <summary>ID za DDV (e.g. SI12345678).</summary>
    public string? VatId { get; set; }
    /// <summary>Matična številka.</summary>
    public string? RegistrationNumber { get; set; }
    public string? Iban { get; set; }
    public string? Bank { get; set; }
    public string? Swift { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Web { get; set; }
    /// <summary>Free text at the bottom of every invoice (court register, share capital, thanks…).</summary>
    public string? FooterText { get; set; }

    /// <summary>VAT included in ride prices, % (taxi transport in Slovenia: 9.5). A taxable company's own rate wins.</summary>
    public decimal VatPercent { get; set; } = 9.5m;
    /// <summary>Text before the year in the invoice number, e.g. "T-" → T-2026-00042.</summary>
    public string NumberPrefix { get; set; } = "";
    /// <summary>Days to pay for companies that pay at the end of the month (delayed payment).</summary>
    public int DueDays { get; set; } = 15;

    public byte[]? Logo { get; set; }
    public string? LogoContentType { get; set; }

    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
