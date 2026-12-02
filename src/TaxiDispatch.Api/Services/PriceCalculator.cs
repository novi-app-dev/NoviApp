using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

public record PriceEstimate(decimal Min, decimal Max);

/// <summary>
/// Ride prices from a tariff:
/// base = start_fee + max(km, min_distance) * price_km;
/// estimate = base ± price_estimation_percentage_margin %; final = base + waiting; discount applied last.
/// Prices are rounded to 0.10.
/// </summary>
public static class PriceCalculator
{
    public static decimal Base(Tariff t, decimal km) => t.StartFee + Math.Max(km, t.MinDistance) * t.PriceKm;

    public static PriceEstimate Estimate(Tariff t, decimal km, decimal? discountPercent)
    {
        var b = Base(t, km);
        var margin = t.PriceEstimationPercentageMargin / 100m;
        return new(Round(Discount(b * (1 - margin), discountPercent)), Round(Discount(b * (1 + margin), discountPercent)));
    }

    public static decimal Final(Tariff t, decimal km, int waitMinutes, decimal? discountPercent) =>
        Round(Discount(Base(t, km) + waitMinutes / 60m * t.WaitTimeHour, discountPercent));

    /// <summary>The final price before the discount (what <see cref="Final"/> would be without one).</summary>
    public static decimal FullFinal(Tariff t, decimal km, int waitMinutes) => Final(t, km, waitMinutes, null);

    private static decimal Discount(decimal price, decimal? percent) =>
        percent is > 0 ? price * (1 - percent.Value / 100m) : price;

    private static decimal Round(decimal price) => Math.Round(price * 10m, MidpointRounding.AwayFromZero) / 10m;
}
