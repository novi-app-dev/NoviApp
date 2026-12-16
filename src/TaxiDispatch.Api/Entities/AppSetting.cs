namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Key / value settings: how this customer wants the system set up, changed on the admin "System settings" page
/// (CommissionPercent, DocumentWarnDays, OrderFormTabOrder, PrebookAlertOptions, PrebookAlertDefault).
/// </summary>
public class AppSetting
{
    public const string CommissionPercent = "CommissionPercent";
    public const string DocumentWarnDays = "DocumentWarnDays";

    /// <summary>Colour theme of users who picked none (light / dark / taxi / contrast; missing row = light). Admin "Appearance".</summary>
    public const string DefaultTheme = "DefaultTheme";
    /// <summary>The installation's name in the headers, login and browser tab (admin Appearance); missing = "TaxiDispatch".</summary>
    public const string AppName = "AppName";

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

    /// <summary>"true" / "false": the driver app shows the stands list (🅿 button, menu; missing row = on). Admin "Driver app".</summary>
    public const string DriverAppShowStands = "DriverAppShowStands";

    /// <summary>"true" / "false": the driver app shows the zones list (missing row = on). Admin "Driver app".</summary>
    public const string DriverAppShowZones = "DriverAppShowZones";

    /// <summary>"true" / "false": the zones list shows the free cars in line (missing row = on).</summary>
    public const string DriverAppZoneFreeCars = "DriverAppZoneFreeCars";

    /// <summary>"true" / "false": the zones list also shows busy cars, to / with a customer (missing row = off).</summary>
    public const string DriverAppZoneBusyCars = "DriverAppZoneBusyCars";

    /// <summary>"true" / "false": drivers get the heat map of busy areas (🔥 on the map; missing row = off).</summary>
    public const string DriverAppHeatMap = "DriverAppHeatMap";

    /// <summary>"true" / "false": the call center shows the stands strip / the zones strip under the header (missing row = on).</summary>
    public const string CallCenterShowStands = "CallCenterShowStands";
    public const string CallCenterShowZones = "CallCenterShowZones";

    public string Key { get; set; } = null!;
    public string Value { get; set; } = null!;
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
