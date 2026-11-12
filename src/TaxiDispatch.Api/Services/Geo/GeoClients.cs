using System.Globalization;
using System.Text.Json.Serialization;

namespace TaxiDispatch.Api.Services.Geo;

public record GeoPoint(double Lat, double Lng)
{
    public string LngLat => string.Create(CultureInfo.InvariantCulture, $"{Lng:0.######},{Lat:0.######}");
}

/// <summary>An address found by Nominatim.</summary>
public record GeoPlace(string DisplayName, double Lat, double Lng, string? Category, string? Type);

/// <summary>Driving route from OSRM.</summary>
public record GeoRoute(decimal DistanceKm, int DurationMin);

/// <summary>
/// Self-hosted Nominatim (config "Nominatim:BaseUrl"). Empty base URL = geocoding off.
/// Errors are logged and return empty / null, so an order is never blocked because the map service is down.
/// </summary>
public class NominatimClient(HttpClient http, ILogger<NominatimClient> log)
{
    public bool Enabled => http.BaseAddress is not null;

    public async Task<List<GeoPlace>> SearchAsync(string text, int limit = 5, CancellationToken ct = default)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(text)) return [];
        try
        {
            var url = $"search?format=jsonv2&countrycodes=si&addressdetails=0&limit={Math.Clamp(limit, 1, 20)}&q={Uri.EscapeDataString(text)}";
            var items = await http.GetFromJsonAsync<List<NominatimItem>>(url, ct) ?? [];
            return items.Select(i => i.ToPlace()).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "Nominatim search failed for {Text}", text);
            return [];
        }
    }

    public async Task<GeoPlace?> ReverseAsync(GeoPoint p, CancellationToken ct = default)
    {
        if (!Enabled) return null;
        try
        {
            var url = string.Create(CultureInfo.InvariantCulture, $"reverse?format=jsonv2&lat={p.Lat}&lon={p.Lng}");
            var item = await http.GetFromJsonAsync<NominatimItem>(url, ct);
            return item?.Lat is null ? null : item.ToPlace();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "Nominatim reverse failed for {Point}", p);
            return null;
        }
    }

    private record NominatimItem(
        [property: JsonPropertyName("display_name")] string? DisplayName,
        [property: JsonPropertyName("lat")] string? Lat,
        [property: JsonPropertyName("lon")] string? Lon,
        [property: JsonPropertyName("category")] string? Category,
        [property: JsonPropertyName("type")] string? Type)
    {
        public GeoPlace ToPlace() => new(DisplayName ?? "",
            double.Parse(Lat!, CultureInfo.InvariantCulture), double.Parse(Lon!, CultureInfo.InvariantCulture), Category, Type);
    }
}

/// <summary>Self-hosted OSRM (config "Osrm:BaseUrl"). Empty base URL = routing off. Errors → null.</summary>
public class OsrmClient(HttpClient http, ILogger<OsrmClient> log)
{
    public bool Enabled => http.BaseAddress is not null;

    public async Task<GeoRoute?> RouteAsync(GeoPoint from, GeoPoint to, CancellationToken ct = default)
    {
        if (!Enabled) return null;
        try
        {
            var res = await http.GetFromJsonAsync<OsrmResponse>(
                $"route/v1/driving/{from.LngLat};{to.LngLat}?overview=false", ct);
            var route = res?.Code == "Ok" ? res.Routes?.FirstOrDefault() : null;
            if (route is null)
            {
                log.LogWarning("OSRM found no route {From} -> {To}: {Code}", from, to, res?.Code);
                return null;
            }
            return new GeoRoute(Math.Round((decimal)route.Distance / 1000m, 2), (int)Math.Ceiling(route.Duration / 60));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "OSRM route failed {From} -> {To}", from, to);
            return null;
        }
    }

    private record OsrmResponse(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("routes")] List<OsrmRoute>? Routes);

    private record OsrmRoute(
        [property: JsonPropertyName("distance")] double Distance,
        [property: JsonPropertyName("duration")] double Duration);
}
