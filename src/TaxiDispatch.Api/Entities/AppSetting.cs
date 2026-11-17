namespace TaxiDispatch.Api.Entities;

/// <summary>Key / value settings changed in the admin page (CommissionPercent, DocumentWarnDays).</summary>
public class AppSetting
{
    public const string CommissionPercent = "CommissionPercent";
    public const string DocumentWarnDays = "DocumentWarnDays";

    public string Key { get; set; } = null!;
    public string Value { get; set; } = null!;
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
