using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Invoicing;

/// <summary>
/// Issues the invoice of a completed ride (once; asking again returns the same invoice) and renders it as PDF.
/// The ride may be live or archived (same id). Numbers run per local year without gaps: issuing takes a database lock.
/// </summary>
public class InvoiceService(TaxiDbContext db, HistoryDbContext history, IConfiguration config)
{
    private const long NumberLock = 731_100_001; // pg_advisory_xact_lock key for invoice numbering

    public record Result(Invoice? Invoice, string? Error, int Status = 400);

    private record RideFacts(long Id, int? CompanyId, string? ClientName, string? CompanyName, string? PassengerName,
        string PickupAddress, string[] Stops, string? DestinationAddress, decimal? DistanceKm, int? WaitMinutes,
        string? Driver, string? Vehicle, string? Tariff, string? PaymentType, decimal? DiscountPercent, decimal? FinalPrice,
        DateTime ServiceAt);

    /// <summary>The ride's invoice, issued now when it has none. Only completed rides with a price get one.</summary>
    public async Task<Result> IssueAsync(long rideId, int userId, CancellationToken ct = default)
    {
        if (await db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.RideId == rideId, ct) is { } existing)
            return new(existing, null);

        var ride = await RideAsync(rideId, ct);
        if (ride is null) return new(null, "Only completed rides get an invoice", 404);
        if (ride.FinalPrice is not { } gross) return new(null, "The ride has no price: enter it before issuing the invoice");

        var settings = await db.InvoiceSetup.AsNoTracking().FirstOrDefaultAsync(ct) ?? new InvoiceSettings();
        if (string.IsNullOrWhiteSpace(settings.IssuerName))
            return new(null, "Fill in the invoice settings (issuer) in System settings first");

        var company = ride.CompanyId is null ? null : await db.Companies.AsNoTracking()
            .Where(c => c.Id == ride.CompanyId)
            .Select(c => new { c.Name, c.Address, c.PostCode, c.TaxId, c.TaxableEntity, c.DefaultTaxRate, c.DelayedPayment })
            .FirstOrDefaultAsync(ct);

        // VAT is included in the ride price: a taxable company's own rate, else the settings rate
        var vatPercent = company is { TaxableEntity: true, DefaultTaxRate: { } own } ? own : settings.VatPercent;
        var net = Math.Round(gross / (1 + vatPercent / 100m), 2, MidpointRounding.AwayFromZero);
        var vat = gross - net;

        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(ToLocal(now));
        var customer = company is not null
            ? new InvoiceCustomer(company.Name, company.Address, company.PostCode, company.TaxId)
            : new InvoiceCustomer(ride.ClientName ?? ride.PassengerName ?? "", null, null, null);
        var issuer = new InvoiceIssuer(settings.IssuerName!.Trim(), settings.Address, settings.PostCity, settings.TaxId,
            settings.VatId, settings.RegistrationNumber, settings.Iban, settings.Bank, settings.Swift, settings.Phone,
            settings.Email, settings.Web);
        var data = new InvoiceData(issuer, customer,
            new InvoiceRide(ride.Id, ride.PickupAddress, ride.Stops, ride.DestinationAddress, ride.DistanceKm, ride.WaitMinutes,
                ride.PassengerName, ride.Driver, ride.Vehicle, ride.Tariff),
            ToLocal(ride.ServiceAt), today,
            company?.DelayedPayment == true ? today.AddDays(settings.DueDays) : null,
            company?.DelayedPayment == true ? null : ride.PaymentType,
            ride.DiscountPercent is > 0 ? ride.DiscountPercent : null,
            settings.FooterText);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_xact_lock({NumberLock})", ct);
        // someone may have issued it while we waited for the lock
        if (await db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.RideId == rideId, ct) is { } raced)
            return new(raced, null);
        var seq = (await db.Invoices.Where(i => i.Year == today.Year).MaxAsync(i => (int?)i.Seq, ct) ?? 0) + 1;
        var invoice = new Invoice
        {
            Number = $"{settings.NumberPrefix}{today.Year}-{seq:00000}", Year = today.Year, Seq = seq,
            RideId = ride.Id, CompanyId = ride.CompanyId, CustomerName = customer.Name,
            IssuedAt = now, IssuedById = userId, Gross = gross, Net = net, VatPercent = vatPercent, Vat = vat, Data = data,
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(invoice, null);
    }

    /// <summary>Company of a completed ride (live or archived), for the partner check; null = no such completed ride.</summary>
    public async Task<(bool Found, int? CompanyId)> RideCompanyAsync(long rideId, CancellationToken ct)
    {
        var ride = await RideAsync(rideId, ct);
        return ride is null ? (false, null) : (true, ride.CompanyId);
    }

    /// <summary>The PDF, with the logo as it is now.</summary>
    public async Task<byte[]> PdfAsync(Invoice invoice, string lang, CancellationToken ct = default)
    {
        var logo = await db.InvoiceSetup.AsNoTracking().Select(s => s.Logo).FirstOrDefaultAsync(ct);
        if (logo is null) return InvoicePdf.Render(invoice, null, lang);
        try { return InvoicePdf.Render(invoice, logo, lang); }
        catch (Exception e) when (e is not InvalidOperationException { Message: var m } || !m.StartsWith("No font"))
        {
            // an image the PDF library can't read must not stop the invoice: print it without the logo
            return InvoicePdf.Render(invoice, null, lang);
        }
    }

    private async Task<RideFacts?> RideAsync(long rideId, CancellationToken ct)
    {
        var live = await db.Rides.AsNoTracking().Where(r => r.Id == rideId && r.Status == RideStatus.Completed)
            .Select(r => new RideFacts(r.Id, r.CompanyId, r.Client != null ? r.Client.Name : null,
                r.Company != null ? r.Company.Name : null, r.PassengerName, r.PickupAddress,
                r.Stops.OrderBy(s => s.Position).Select(s => s.Address).ToArray(), r.DestinationAddress,
                r.FinalDistanceKm ?? r.RouteDistanceKm, r.WaitMinutes,
                r.Driver != null ? r.Driver.Name + " " + r.Driver.Surname : null, r.Vehicle != null ? r.Vehicle.Registration : null,
                r.Tariff.Name, r.PaymentType != null ? r.PaymentType.Name : null, r.DiscountPercent, r.FinalPrice,
                r.CompletedAt ?? r.PickupAt ?? r.CreatedAt))
            .FirstOrDefaultAsync(ct);
        if (live is not null) return live;
        return await history.Rides.AsNoTracking().Where(r => r.Id == rideId && r.Status == RideStatus.Completed)
            .Select(r => new RideFacts(r.Id, r.CompanyId, r.ClientName, r.CompanyName, r.PassengerName, r.PickupAddress,
                r.Stops, r.DestinationAddress, r.FinalDistanceKm ?? r.RouteDistanceKm, r.WaitMinutes, r.DriverName,
                r.VehicleRegistration, r.TariffName, r.PaymentTypeName, r.DiscountPercent, r.FinalPrice,
                r.CompletedAt ?? r.RideAt))
            .FirstOrDefaultAsync(ct);
    }

    private DateTime ToLocal(DateTime utc)
    {
        var tz = config["Stats:TimeZone"] is { Length: > 0 } name ? name : "Europe/Ljubljana";
        return TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var zone)
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)
            : utc;
    }
}
