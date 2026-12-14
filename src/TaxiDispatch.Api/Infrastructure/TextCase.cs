using System.Globalization;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>Texts typed in capitals ("VODOVODNA CESTA", "MATJAŽ NOVAK") made readable for customers.</summary>
public static class TextCase
{
    /// <summary>
    /// Title case per language when the text has letters and none of them is lower case; mixed-case text
    /// ("Hotel Union d.o.o.") stays as it is. Company forms come out lower case (d.o.o., s.p., d.d.).
    /// </summary>
    public static string? Nice(string? text, string lang = "en")
    {
        if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsLetter) || text.Any(char.IsLower)) return text;
        var culture = CultureInfo.GetCultureInfo(lang switch { "sl" => "sl-SI", "de" => "de-DE", "sr" => "sr-Latn-RS", _ => "en-GB" });
        var result = culture.TextInfo.ToTitleCase(text.ToLower(culture));
        foreach (var form in new[] { "d.o.o.", "s.p.", "d.d." })
            result = result.Replace(culture.TextInfo.ToTitleCase(form), form, StringComparison.Ordinal);
        return result;
    }
}
