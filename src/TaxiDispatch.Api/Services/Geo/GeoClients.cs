using System.Globalization;
using System.Text.Json.Serialization;

namespace TaxiDispatch.Api.Services.Geo;

public record GeoPoint(double Lat, double Lng)
{
    public string LngLat => string.Create(CultureInfo.InvariantCulture, $"{Lng:0.######},{Lat:0.######}");

    /// <summary>Straight-line (great circle) distance in km.</summary>
    public double DistanceKm(GeoPoint other)
    {
        const double r = 6371.0, rad = Math.PI / 180;
        var dLat = (other.Lat - Lat) * rad;
        var dLng = (other.Lng - Lng) * rad;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(Lat * rad) * Math.Cos(other.Lat * rad) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

/// <summary>An address found by Nominatim.</summary>
public record GeoPlace(string DisplayName, double Lat, double Lng, string? Category, string? Type);

/// <summary>A saved place (POI) near a point on the map; DistanceM = straight line in whole metres.</summary>
public record NearbyPlace(string DisplayName, double Lat, double Lng, string Category, int DistanceM);

/// <summary>Driving route from OSRM. Shape = the route line as [lat, lng] points (only when asked for).</summary>
public record GeoRoute(decimal DistanceKm, int DurationMin, List<double[]>? Shape = null);

/// <summary>Driving distance / time from one source to the destination of a table request.</summary>
public record GeoLeg(decimal DistanceKm, int DurationMin);

/// <summary>
/// Self-hosted Nominatim (config "Nominatim:BaseUrl"). Empty base URL = geocoding off.
/// Errors are logged and return empty / null, so an order is never blocked because the map service is down.
/// </summary>
public class NominatimClient(HttpClient http, IConfiguration config, ILogger<NominatimClient> log)
{
    public bool Enabled => http.BaseAddress is not null;

    /// <summary>Countries searched (Nominatim countrycodes, e.g. "si" or "at"; per installation).</summary>
    private string Countries => config["Nominatim:CountryCodes"] is { Length: > 0 } c ? c : "si";

    public async Task<List<GeoPlace>> SearchAsync(string text, int limit = 5, CancellationToken ct = default)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(text)) return [];
        try
        {
            var url = $"search?format=jsonv2&countrycodes={Uri.EscapeDataString(Countries)}&addressdetails=0&limit={Math.Clamp(limit, 1, 20)}&q={Uri.EscapeDataString(text)}";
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

    /// <param name="shape">true = also return the route line (overview=full, GeoJSON).</param>
    public Task<GeoRoute?> RouteAsync(GeoPoint from, GeoPoint to, bool shape = false, CancellationToken ct = default) =>
        RouteAsync([from, to], shape, ct);

    /// <summary>Route through the points in this order (pickup, stops…, destination); distance and time are the totals.</summary>
    public async Task<GeoRoute?> RouteAsync(IReadOnlyList<GeoPoint> points, bool shape = false, CancellationToken ct = default)
    {
        if (!Enabled || points.Count < 2) return null;
        try
        {
            var overview = shape ? "full&geometries=geojson" : "false";
            var res = await http.GetFromJsonAsync<OsrmResponse>(
                $"route/v1/driving/{string.Join(';', points.Select(p => p.LngLat))}?overview={overview}", ct);
            var route = res?.Code == "Ok" ? res.Routes?.FirstOrDefault() : null;
            if (route is null)
            {
                log.LogWarning("OSRM found no route {From} -> {To} ({Count} points): {Code}", points[0], points[^1], points.Count, res?.Code);
                return null;
            }
            // GeoJSON is [lng, lat]; Leaflet wants [lat, lng]
            var line = shape ? route.Geometry?.Coordinates?.Select(c => new[] { c[1], c[0] }).ToList() : null;
            return new GeoRoute(Math.Round((decimal)route.Distance / 1000m, 2), (int)Math.Ceiling(route.Duration / 60), line);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "OSRM route failed {From} -> {To} ({Count} points)", points[0], points[^1], points.Count);
            return null;
        }
    }

    /// <summary>
    /// Driving distance and time from each source to one destination, in one OSRM table request.
    /// One entry per source (null = unreachable); null when routing is off or fails.
    /// </summary>
    public async Task<List<GeoLeg?>?> TableAsync(IReadOnlyList<GeoPoint> sources, GeoPoint destination, CancellationToken ct = default)
    {
        if (!Enabled || sources.Count == 0) return null;
        try
        {
            var coords = string.Join(';', sources.Select(s => s.LngLat).Append(destination.LngLat));
            var sourceIndexes = string.Join(';', Enumerable.Range(0, sources.Count));
            var res = await http.GetFromJsonAsync<OsrmTable>(
                $"table/v1/driving/{coords}?sources={sourceIndexes}&destinations={sources.Count}&annotations=duration,distance", ct);
            if (res is not { Code: "Ok", Durations: { } durations, Distances: { } distances }
                || durations.Count != sources.Count || distances.Count != sources.Count)
            {
                log.LogWarning("OSRM table failed: {Code}", res?.Code);
                return null;
            }
            return Enumerable.Range(0, sources.Count).Select(i =>
                durations[i].FirstOrDefault() is { } duration && distances[i].FirstOrDefault() is { } distance
                    ? new GeoLeg(Math.Round((decimal)distance / 1000m, 2), (int)Math.Ceiling(duration / 60))
                    : null).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "OSRM table failed for {Count} sources", sources.Count);
            return null;
        }
    }

    private record OsrmResponse(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("routes")] List<OsrmRoute>? Routes);

    private record OsrmRoute(
        [property: JsonPropertyName("distance")] double Distance,
        [property: JsonPropertyName("duration")] double Duration,
        [property: JsonPropertyName("geometry")] OsrmGeometry? Geometry);

    private record OsrmGeometry([property: JsonPropertyName("coordinates")] List<double[]>? Coordinates);

    private record OsrmTable(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("durations")] List<List<double?>>? Durations,
        [property: JsonPropertyName("distances")] List<List<double?>>? Distances);
}
