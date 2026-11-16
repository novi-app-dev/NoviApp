namespace TaxiDispatch.Api.Entities;

/// <summary>Key / value settings changed in the admin page (e.g. CommissionPercent).</summary>
public class AppSetting
{
    public const string CommissionPercent = "CommissionPercent";

    public string Key { get; set; } = null!;
    public string Value { get; set; } = null!;
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
