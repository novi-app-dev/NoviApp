namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Invoice for one completed ride (user's choice: numbered invoice, issued once per ride, VAT included in the ride price).
/// Number = prefix + year + "-" + sequence within the local year (e.g. 2026-00042). Everything printed is frozen in
/// <see cref="Data"/> when the invoice is issued, so a later export gives the same document even after the ride is
/// archived or the company / settings change. ride_id has no foreign key: rides move to the history database.
/// Fiscal verification (FURS ZOI / EOR) is not done yet.
/// </summary>
public class Invoice
{
    public int Id { get; set; }
    public string Number { get; set; } = null!;
    public int Year { get; set; }
    public int Seq { get; set; }

    /// <summary>The ride (live or archived, same id). One invoice per ride.</summary>
    public long RideId { get; set; }

    public int? CompanyId { get; set; }
    public Company? Company { get; set; }
    public string CustomerName { get; set; } = null!;

    public DateTime IssuedAt { get; set; }
    public int IssuedById { get; set; }

    /// <summary>Gross = the ride price (VAT included); Net + Vat = Gross.</summary>
    public decimal Gross { get; set; }
    public decimal Net { get; set; }
    public decimal VatPercent { get; set; }
    public decimal Vat { get; set; }

    /// <summary>Issuer, customer and ride as printed (jsonb, <see cref="InvoiceData"/>).</summary>
    public InvoiceData Data { get; set; } = null!;
}

public record InvoiceData(InvoiceIssuer Issuer, InvoiceCustomer Customer, InvoiceRide Ride, DateTime ServiceAt,
    DateOnly IssueDate, DateOnly? DueDate, string? PaidWith, decimal? DiscountPercent, string? FooterText,
    string Currency = "EUR");

public record InvoiceIssuer(string Name, string? Address, string? PostCity, string? TaxId, string? VatId,
    string? RegistrationNumber, string? Iban, string? Bank, string? Swift, string? Phone, string? Email, string? Web);

public record InvoiceCustomer(string Name, string? Address, string? PostCode, string? TaxId);

public record InvoiceRide(long Id, string PickupAddress, string[] Stops, string? DestinationAddress, decimal? DistanceKm,
    int? WaitMinutes, string? PassengerName, string? Driver, string? Vehicle, string? Tariff);
