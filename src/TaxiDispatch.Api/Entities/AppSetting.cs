namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Key / value settings: how this customer wants the system set up, changed on the admin "System settings" page
/// (CommissionPercent, DocumentWarnDays, OrderFormTabOrder).
/// </summary>
public class AppSetting
{
    public const string CommissionPercent = "CommissionPercent";
    public const string DocumentWarnDays = "DocumentWarnDays";

    /// <summary>Comma-separated order form field keys that Tab / Enter visit, in order (missing row = the built-in order).</summary>
    public const string OrderFormTabOrder = "OrderFormTabOrder";

    public string Key { get; set; } = null!;
    public string Value { get; set; } = null!;
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
