namespace TaxiDispatch.Api.Entities;

/// <summary>
/// The installation's own logo (one row, id 1), shown in every screen header, the login form, the browser tab, the partner
/// portal, the driver app and the customer pages. No row / no logo = the built-in default (wwwroot/logo.svg).
/// The default colour theme is the app setting <see cref="AppSetting.DefaultTheme"/>.
/// </summary>
public class Branding
{
    public const int SingleId = 1;
    public const int MaxLogoBytes = 500 * 1024;

    public int Id { get; set; } = SingleId;

    /// <summary>PNG, JPEG or WebP (checked by magic bytes).</summary>
    public byte[]? Logo { get; set; }
    public string? LogoType { get; set; }

    /// <summary>Optional second logo for dark backgrounds (dark theme, the dark headers of the taxi theme); none = <see cref="Logo"/>.</summary>
    public byte[]? LogoDark { get; set; }
    public string? LogoDarkType { get; set; }

    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
