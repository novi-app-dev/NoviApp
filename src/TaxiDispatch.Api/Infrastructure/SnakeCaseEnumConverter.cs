using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>Stores an enum as snake_case text: RideStatus.PickedUp ↔ 'picked_up'.</summary>
public class SnakeCaseEnumConverter<T>() : ValueConverter<T, string>(v => ToDb(v), v => FromDb(v))
    where T : struct, Enum
{
    private static readonly Dictionary<T, string> Names = Enum.GetValues<T>().ToDictionary(e => e, e => Snake(e.ToString()));
    private static readonly Dictionary<string, T> Values = Names.ToDictionary(kv => kv.Value, kv => kv.Key);

    public static string ToDb(T value) => Names[value];
    public static T FromDb(string value) => Values[value];

    /// <summary>SQL list for a check constraint: 'ordered', 'assigned', ...</summary>
    public static string SqlList => string.Join(", ", Names.Values.Select(n => $"'{n}'"));

    private static string Snake(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name)
        {
            if (char.IsUpper(c) && sb.Length > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
