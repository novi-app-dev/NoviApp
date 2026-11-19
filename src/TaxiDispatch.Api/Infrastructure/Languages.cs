namespace TaxiDispatch.Api.Infrastructure;

/// <summary>
/// Languages of the screens and of the API's messages. English is the default and the source text; Serbian is Latin script.
/// The front end sends the user's language as Accept-Language on every request.
/// </summary>
public static class Languages
{
    public const string Default = "en";
    public static readonly string[] Supported = ["en", "sl", "de", "sr"];

    public static bool IsSupported(string? code) => code is not null && Supported.Contains(code);

    /// <summary>First supported language in the request's Accept-Language header ("sl", "sl-SI", "sr-Latn" …), else English.</summary>
    public static string FromRequest(HttpContext? http)
    {
        var header = http?.Request.Headers.AcceptLanguage.ToString();
        if (string.IsNullOrWhiteSpace(header)) return Default;
        foreach (var part in header.Split(','))
        {
            var code = part.Split(';')[0].Trim().Split('-')[0].ToLowerInvariant();
            if (IsSupported(code)) return code;
        }
        return Default;
    }
}
