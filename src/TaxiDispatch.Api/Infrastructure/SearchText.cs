namespace TaxiDispatch.Api.Infrastructure;

public static class SearchText
{
    /// <summary>"%text%" for ILIKE with escape character '\': % and _ typed by the user are matched literally.</summary>
    public static string Like(string text) =>
        "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
