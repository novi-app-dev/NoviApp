using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

/// <summary>VAT rate included in a ride price: a taxable company's own rate, else the invoice settings rate.</summary>
public static class VatRate
{
    public static async Task<decimal> ForAsync(TaxiDbContext db, int? companyId, CancellationToken ct = default)
    {
        if (companyId is not null
            && await db.Companies.AsNoTracking().Where(c => c.Id == companyId && c.TaxableEntity)
                .Select(c => c.DefaultTaxRate).FirstOrDefaultAsync(ct) is { } own)
            return own;
        return await db.InvoiceSetup.AsNoTracking().Select(s => (decimal?)s.VatPercent).FirstOrDefaultAsync(ct)
            ?? new InvoiceSettings().VatPercent;
    }

    /// <summary>Net and VAT of a gross price that includes VAT (net rounded to cents, VAT = the rest).</summary>
    public static (decimal Net, decimal Vat) Split(decimal gross, decimal percent)
    {
        var net = Math.Round(gross / (1 + percent / 100m), 2, MidpointRounding.AwayFromZero);
        return (net, gross - net);
    }
}

/// <summary>
/// The payment breakdown saved on a completed ride: full price, discount, VAT and the company's commission.
/// Commission % = 0 for a driver on a fixed monthly payment, else the driver's own %, else app_settings CommissionPercent;
/// commission € = final price (with VAT) × %.
/// </summary>
public static class RidePayment
{
    /// <param name="computedFull">Price before the discount when the final price came from the tariff; null = typed by hand.</param>
    /// <param name="freeze">true on completion: take the driver's payment terms and the VAT rate now. false on a correction:
    /// keep the frozen ones (rides completed before the breakdown existed get them now).</param>
    public static async Task ApplyAsync(TaxiDbContext db, Ride r, decimal? computedFull, bool freeze, CancellationToken ct = default)
    {
        if (freeze || r.DriverMonthlyPayment is null || r.CommissionPercent is null)
        {
            var driver = await db.Drivers.AsNoTracking().Where(d => d.Id == r.DriverId)
                .Select(d => new { d.MonthlyPayment, d.CommissionPercent }).FirstOrDefaultAsync(ct);
            r.DriverMonthlyPayment = driver?.MonthlyPayment ?? false;
            r.CommissionPercent = r.DriverMonthlyPayment == true ? 0m
                : driver?.CommissionPercent ?? await SettingsController.CommissionPercentAsync(db);
        }

        if (r.FinalPrice is not { } final)
        {
            r.FullPrice = r.DiscountAmount = r.VatPercent = r.VatAmount = r.NetPrice = r.CommissionAmount = null;
            return;
        }

        var full = computedFull ?? FullFromFinal(final, r.DiscountPercent);
        r.FullPrice = Math.Max(full, final);
        r.DiscountAmount = r.FullPrice - final;

        if (freeze || r.VatPercent is null) r.VatPercent = await VatRate.ForAsync(db, r.CompanyId, ct);
        (r.NetPrice, r.VatAmount) = VatRate.Split(final, r.VatPercent.Value);

        r.CommissionAmount = Math.Round(final * r.CommissionPercent!.Value / 100m, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Price before the discount for a price typed by hand: final / (1 − discount), rounded to 0.10 like tariff prices.</summary>
    public static decimal FullFromFinal(decimal final, decimal? discountPercent) =>
        discountPercent is > 0 and < 100
            ? Math.Round(final / (1 - discountPercent.Value / 100m) * 10m, MidpointRounding.AwayFromZero) / 10m
            : final;
}
