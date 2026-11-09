namespace TaxiDispatch.Api.Entities;

public class Tariff
{
    public int Id { get; set; }
    public string Name { get; set; } = null!;
    public decimal StartFee { get; set; }
    public decimal PriceKm { get; set; }

    /// <summary>Price per hour of waiting.</summary>
    public decimal WaitTimeHour { get; set; }

    /// <summary>Kilometres charged at minimum.</summary>
    public decimal MinDistance { get; set; }

    /// <summary>0 - 100.</summary>
    public decimal PriceEstimationPercentageMargin { get; set; }

    /// <summary>At most one tariff can be the default (enforced by a filtered unique index).</summary>
    public bool IsDefault { get; set; }
}
