namespace TaxiDispatch.Api.Infrastructure;

/// <summary>
/// Colour themes of the screens (user's choice: each user picks one, the admin sets the installation's default).
/// The front ends hold the colours; the API only stores the name.
/// </summary>
public static class Themes
{
    public const string Default = "light";

    /// <summary>light = today's look, dark, taxi = taxi yellow, contrast = high contrast.</summary>
    public static readonly string[] Supported = ["light", "dark", "taxi", "contrast"];

    public static bool IsSupported(string? name) => name is not null && Supported.Contains(name);
}
