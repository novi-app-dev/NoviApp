namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Key / value settings: how this customer wants the system set up, changed on the admin "System settings" page
/// (CommissionPercent, DocumentWarnDays, OrderFormTabOrder, PrebookAlertOptions, PrebookAlertDefault).
/// </summary>
public class AppSetting
{
    public const string CommissionPercent = "CommissionPercent";
    public const string DocumentWarnDays = "DocumentWarnDays";

    /// <summary>Seconds a driver logged in to a car has to accept / decline an offered ride, then it goes back to Ordered. Default 30, 0 = off.</summary>
    public const string RideOfferTimeoutSeconds = "RideOfferTimeoutSeconds";

    /// <summary>Minutes without a word from the driver app after which a running shift ends (reason timeout). Default 30.</summary>
    public const string ShiftTimeoutMinutes = "ShiftTimeoutMinutes";

    /// <summary>Comma-separated order form field keys that Tab / Enter visit, in order (missing row = the built-in order).</summary>
    public const string OrderFormTabOrder = "OrderFormTabOrder";

    /// <summary>Comma-separated minutes offered as "send ahead" for pre-booked rides, e.g. "15,30,45,60".</summary>
    public const string PrebookAlertOptions = "PrebookAlertOptions";

    /// <summary>The preselected "send ahead" minutes (one of the options).</summary>
    public const string PrebookAlertDefault = "PrebookAlertDefault";

    /// <summary>"true" / "false": email the company when its ride is completed (missing row = on).</summary>
    public const string RideEmailEnabled = "RideEmailEnabled";

    /// <summary>Language of the ride email when the order chose none: en / sl / de / sr (missing row = sl).</summary>
    public const string RideEmailLanguage = "RideEmailLanguage";

    public string Key { get; set; } = null!;
    public string Value { get; set; } = null!;
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
