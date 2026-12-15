namespace TaxiDispatch.Api.Services.Units;

/// <summary>
/// Hexagon grid for the driver heat map (pointy-top, axial q / r) on a flat projection around <see cref="RefLat"/>:
/// x = lng · cos(RefLat) · 111 320 m, y = lat · 110 574 m (good enough for one city / country). The driver app draws
/// the same hexagons from the centre + size (src/format.ts hexCorners), so both use these numbers.
/// </summary>
public sealed class HexGrid(double cellMeters)
{
    public const double RefLat = 46.0;
    private const double MetersPerLat = 110_574;
    private static readonly double MetersPerLng = 111_320 * Math.Cos(RefLat * Math.PI / 180);
    private static readonly double Sqrt3 = Math.Sqrt(3);

    /// <summary>Width across the flat sides in metres (what "500 m hexagons" means).</summary>
    public double CellMeters { get; } = cellMeters;

    /// <summary>Centre to corner.</summary>
    private double Size => CellMeters / Sqrt3;

    public (int Q, int R) Cell(double lat, double lng)
    {
        double x = lng * MetersPerLng, y = lat * MetersPerLat;
        double q = (Sqrt3 / 3 * x - y / 3) / Size, r = 2.0 / 3 * y / Size;
        // cube rounding
        double s = -q - r;
        double rq = Math.Round(q), rr = Math.Round(r), rs = Math.Round(s);
        double dq = Math.Abs(rq - q), dr = Math.Abs(rr - r), ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds) rq = -rr - rs;
        else if (dr > ds) rr = -rq - rs;
        return ((int)rq, (int)rr);
    }

    public (double Lat, double Lng) Center(int q, int r)
    {
        double x = Size * (Sqrt3 * q + Sqrt3 / 2 * r), y = Size * 1.5 * r;
        return (y / MetersPerLat, x / MetersPerLng);
    }

    public (double Lat, double Lng)[] Corners(int q, int r)
    {
        var (lat, lng) = Center(q, r);
        double cx = lng * MetersPerLng, cy = lat * MetersPerLat;
        return Enumerable.Range(0, 6).Select(i =>
        {
            var a = (60 * i - 30) * Math.PI / 180;
            return ((cy + Size * Math.Sin(a)) / MetersPerLat, (cx + Size * Math.Cos(a)) / MetersPerLng);
        }).ToArray();
    }
}
