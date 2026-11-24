using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>JSON options for jsonb columns stored through a value converter (camelCase, enums as text).</summary>
public static class JsonColumn
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}
