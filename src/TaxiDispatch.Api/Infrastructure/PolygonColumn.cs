using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>
/// Map polygons (zones, stands) are stored as jsonb: [[lat, lon], ...], not closed. No PostGIS needed for a few
/// hundred corners; <see cref="Polygons.Contains"/> does point-in-polygon in C#.
/// </summary>
public static class PolygonColumn
{
    private static string Json(double[][] v) => JsonSerializer.Serialize(v);

    public static PropertyBuilder<double[][]> HasPolygon(this PropertyBuilder<double[][]> p) =>
        p.HasColumnType("jsonb")
            .HasConversion(
                v => Json(v),
                v => JsonSerializer.Deserialize<double[][]>(v, (JsonSerializerOptions?)null) ?? Array.Empty<double[]>(),
                new ValueComparer<double[][]>(
                    (a, b) => Json(a!) == Json(b!),
                    v => Json(v).GetHashCode(),
                    v => v.Select(x => x.ToArray()).ToArray()));
}

public static class Polygons
{
    /// <summary>
    /// Checks a polygon from a request: at least 3 corners, each [lat, lon] in range. Returns the cleaned polygon
    /// (rounded to 7 decimals ≈ 1 cm, repeated corners and a closing corner dropped) or an error message.
    /// </summary>
    public static (double[][]? Polygon, string? Error) Clean(double[][]? points, string name)
    {
        if (points is null) return (null, $"{name}: draw the polygon on the map.");
        var list = new List<double[]>();
        foreach (var p in points)
        {
            if (p is not { Length: 2 } || !double.IsFinite(p[0]) || !double.IsFinite(p[1]) || p[0] is < -90 or > 90 || p[1] is < -180 or > 180)
                return (null, $"{name}: every corner must be [lat, lon].");
            var q = new[] { Math.Round(p[0], 7), Math.Round(p[1], 7) };
            if (list.Count > 0 && list[^1][0] == q[0] && list[^1][1] == q[1]) continue; // same corner twice in a row
            list.Add(q);
        }
        if (list.Count > 1 && list[0][0] == list[^1][0] && list[0][1] == list[^1][1]) list.RemoveAt(list.Count - 1);
        if (list.Count < 3) return (null, $"{name}: a polygon needs at least 3 corners.");
        if (list.Count > 2000) return (null, $"{name}: at most 2000 corners.");
        return (list.ToArray(), null);
    }

    /// <summary>Average of the corners (good enough as a centre point for these small areas).</summary>
    public static (double Lat, double Lon) Center(double[][] polygon) =>
        (Math.Round(polygon.Average(p => p[0]), 7), Math.Round(polygon.Average(p => p[1]), 7));

    /// <summary>Ray casting point-in-polygon on lat / lon (fine at city scale).</summary>
    public static bool Contains(double[][] polygon, double lat, double lon)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            double yi = polygon[i][0], xi = polygon[i][1], yj = polygon[j][0], xj = polygon[j][1];
            if ((yi > lat) != (yj > lat) && lon < (xj - xi) * (lat - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }
}
