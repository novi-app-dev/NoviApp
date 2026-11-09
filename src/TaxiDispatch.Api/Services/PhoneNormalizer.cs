using System.Text;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Turns any caller ID or typed number into E.164 (+38641123456) so the same number
/// is always stored and searched the same way. Use it everywhere a number enters the system.
/// </summary>
public class PhoneNormalizer(IConfiguration config)
{
    /// <summary>Stored instead of a number when the caller ID is hidden.</summary>
    public const string Anonymous = "ANONYMOUS";

    private readonly string _countryCode = config["Phone:DefaultCountryCode"] ?? "386";

    /// <summary>Returns null when the input has no digits.</summary>
    public string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        var trimmed = input.Trim();
        var digits = new StringBuilder();
        foreach (var ch in trimmed)
            if (char.IsAsciiDigit(ch)) digits.Append(ch);
        if (digits.Length == 0) return null;

        var d = digits.ToString();
        if (trimmed.StartsWith('+')) return "+" + d;
        if (d.StartsWith("00")) return "+" + d[2..];
        if (d.StartsWith('0')) return "+" + _countryCode + d[1..];
        // no prefix at all: short = local number, long = international without '+'
        return d.Length <= 9 ? "+" + _countryCode + d : "+" + d;
    }
}
