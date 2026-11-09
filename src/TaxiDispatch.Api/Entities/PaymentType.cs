namespace TaxiDispatch.Api.Entities;

public class PaymentType
{
    public int Id { get; set; }
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;

    /// <summary>Can be picked by a dispatcher in the call center.</summary>
    public bool CallCenter { get; set; } = true;

    /// <summary>Can be picked by the end user (app/web).</summary>
    public bool User { get; set; } = true;
}
