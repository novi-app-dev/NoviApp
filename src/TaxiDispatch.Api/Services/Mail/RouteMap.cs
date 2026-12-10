using System.Collections.Concurrent;
using System.Globalization;
using SkiaSharp;
using TaxiDispatch.Api.Services.Invoicing;

namespace TaxiDispatch.Api.Services.Mail;

public record MapPoint(double Lat, double Lng);

/// <param name="Line">The car's track (or the planned route when Planned).</param>
/// <param name="Planned">True = no track was recorded: the line is the route from OSRM (drawn dashed).</param>
public record RouteMapInput(IReadOnlyList<MapPoint> Line, bool Planned, MapPoint? Pickup, IReadOnlyList<MapPoint> Stops,
    MapPoint? Destination);

/// <summary>
/// Draws a ride's route on OpenStreetMap tiles as a PNG for the ride-end email: the line, A = pickup, numbered stops,
/// B = destination. Tiles come from Map:TileUrl (cached in memory); when they can't be loaded the line is drawn on a plain
/// background, so the mail still goes.
/// </summary>
public class RouteMap(HttpClient http, IConfiguration config, ILogger<RouteMap> log)
{
    public const int Width = 600, Height = 360, Padding = 36, TileSize = 256, MaxZoom = 17;
    private const int CacheLimit = 3000;
    private static readonly ConcurrentDictionary<string, byte[]> Tiles = new();

    private static readonly SKColor Background = new(0xE9, 0xE5, 0xDC);
    private static readonly SKColor LineColor = new(0x1F, 0x6F, 0xEB);
    private static readonly SKColor PickupColor = new(0x1B, 0xAF, 0x7A);
    private static readonly SKColor DestinationColor = new(0xE3, 0x49, 0x48);
    private static readonly SKColor StopColor = new(0x62, 0x50, 0xD6);

    public async Task<byte[]?> RenderAsync(RouteMapInput input, CancellationToken ct = default)
    {
        var all = input.Line.Concat(input.Stops)
            .Concat(new[] { input.Pickup, input.Destination }.OfType<MapPoint>()).ToList();
        if (all.Count == 0) return null;

        var (zoom, left, top) = Fit(all, Width, Height, Padding);
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height));
        var canvas = surface.Canvas;
        canvas.Clear(Background);
        await DrawTilesAsync(canvas, zoom, left, top, ct);

        SKPoint Px(MapPoint p) { var (x, y) = Project(p, zoom); return new((float)(x - left), (float)(y - top)); }

        if (input.Line.Count >= 2)
        {
            using var path = new SKPath();
            path.MoveTo(Px(input.Line[0]));
            foreach (var p in input.Line.Skip(1)) path.LineTo(Px(p));
            using var halo = new SKPaint { Color = SKColors.White.WithAlpha(220), StrokeWidth = 9, IsStroke = true, IsAntialias = true,
                StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
            using var line = new SKPaint { Color = LineColor, StrokeWidth = 5, IsStroke = true, IsAntialias = true,
                StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
                PathEffect = input.Planned ? SKPathEffect.CreateDash([12, 9], 0) : null };
            canvas.DrawPath(path, halo);
            canvas.DrawPath(path, line);
        }

        using var typeface = Typeface();
        for (var i = 0; i < input.Stops.Count; i++) Marker(canvas, Px(input.Stops[i]), StopColor, (i + 1).ToString(CultureInfo.InvariantCulture), typeface);
        if (input.Pickup is { } a) Marker(canvas, Px(a), PickupColor, "A", typeface);
        if (input.Destination is { } b) Marker(canvas, Px(b), DestinationColor, "B", typeface);
        Attribution(canvas, config["Map:Attribution"] is { Length: > 0 } att ? att : "© OpenStreetMap contributors", typeface);

        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    // ---- map math (Web Mercator, as the tiles) ----

    /// <summary>World pixel coordinates of a point at a zoom level.</summary>
    public static (double X, double Y) Project(MapPoint p, int zoom)
    {
        var scale = TileSize * Math.Pow(2, zoom);
        var lat = Math.Clamp(p.Lat, -85.05112878, 85.05112878) * Math.PI / 180;
        var x = (p.Lng + 180) / 360 * scale;
        var y = (1 - Math.Log(Math.Tan(lat) + 1 / Math.Cos(lat)) / Math.PI) / 2 * scale;
        return (x, y);
    }

    /// <summary>Highest zoom (≤ MaxZoom) at which all points fit inside the picture minus the padding, and the picture's
    /// top-left corner in world pixels (points centred).</summary>
    public static (int Zoom, double Left, double Top) Fit(IReadOnlyCollection<MapPoint> points, int width, int height, int padding)
    {
        for (var z = MaxZoom; z >= 1; z--)
        {
            var px = points.Select(p => Project(p, z)).ToList();
            double minX = px.Min(p => p.X), maxX = px.Max(p => p.X), minY = px.Min(p => p.Y), maxY = px.Max(p => p.Y);
            if (maxX - minX <= width - 2 * padding && maxY - minY <= height - 2 * padding || z == 1)
                return (z, (minX + maxX) / 2 - width / 2.0, (minY + maxY) / 2 - height / 2.0);
        }
        throw new InvalidOperationException("unreachable");
    }

    /// <summary>The tiles (x, y) covering a picture whose top-left corner is at (left, top) world pixels.
    /// x is not wrapped round the world (the tile URL wraps it), so it also gives the tile's place in the picture.</summary>
    public static List<(int X, int Y)> TilesFor(int zoom, double left, double top, int width, int height)
    {
        var tiles = new List<(int X, int Y)>();
        for (var tx = (int)Math.Floor(left / TileSize); tx <= (int)Math.Floor((left + width - 1) / TileSize); tx++)
        for (var ty = (int)Math.Floor(top / TileSize); ty <= (int)Math.Floor((top + height - 1) / TileSize); ty++)
            if (ty >= 0 && ty < 1 << zoom) tiles.Add((tx, ty));
        return tiles;
    }

    private async Task DrawTilesAsync(SKCanvas canvas, int zoom, double left, double top, CancellationToken ct)
    {
        var template = config["Map:TileUrl"];
        if (string.IsNullOrWhiteSpace(template)) return;
        var tiles = TilesFor(zoom, left, top, Width, Height);

        var images = await Task.WhenAll(tiles.Select(t => TileAsync(template, zoom, t.X, t.Y, ct)));
        var failed = 0;
        for (var i = 0; i < tiles.Count; i++)
        {
            if (images[i] is not { } bytes) { failed++; continue; }
            using var bitmap = SKBitmap.Decode(bytes);
            if (bitmap is null) { failed++; continue; }
            canvas.DrawBitmap(bitmap, (float)(tiles[i].X * TileSize - left), (float)(tiles[i].Y * TileSize - top));
        }
        if (failed > 0) log.LogWarning("Route map: {Failed} of {Count} map tiles could not be loaded", failed, tiles.Count);
    }

    private async Task<byte[]?> TileAsync(string template, int z, int x, int y, CancellationToken ct)
    {
        var wrapped = ((x % (1 << z)) + (1 << z)) % (1 << z);
        var url = template.Replace("{s}", "a").Replace("{z}", z.ToString(CultureInfo.InvariantCulture))
            .Replace("{x}", wrapped.ToString(CultureInfo.InvariantCulture)).Replace("{y}", y.ToString(CultureInfo.InvariantCulture));
        if (Tiles.TryGetValue(url, out var cached)) return cached;
        try
        {
            var bytes = await http.GetByteArrayAsync(url, ct);
            if (Tiles.Count >= CacheLimit) Tiles.Clear();
            Tiles[url] = bytes;
            return bytes;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    // ---- drawing ----

    /// <summary>DejaVu Sans Bold (the invoice font) when installed: the container's Skia build has no system fonts.</summary>
    private static SKTypeface Typeface() =>
        InvoiceFonts.BoldFile is { } file ? SKTypeface.FromFile(file) ?? SKTypeface.Default : SKTypeface.Default;

    private static void Marker(SKCanvas canvas, SKPoint at, SKColor color, string label, SKTypeface typeface)
    {
        using var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(70), IsAntialias = true };
        using var ring = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var fill = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawCircle(at.X + 1, at.Y + 2, 13, shadow);
        canvas.DrawCircle(at, 13, ring);
        canvas.DrawCircle(at, 10.5f, fill);
        using var font = new SKFont(typeface, 13);
        using var text = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(label, at.X, at.Y + 4.5f, SKTextAlign.Center, font, text);
    }

    private static void Attribution(SKCanvas canvas, string textValue, SKTypeface typeface)
    {
        using var font = new SKFont(typeface, 10);
        var w = font.MeasureText(textValue);
        using var bg = new SKPaint { Color = SKColors.White.WithAlpha(200) };
        canvas.DrawRect(Width - w - 10, Height - 16, w + 10, 16, bg);
        using var text = new SKPaint { Color = new SKColor(0x44, 0x44, 0x44), IsAntialias = true };
        canvas.DrawText(textValue, Width - 5, Height - 4.5f, SKTextAlign.Right, font, text);
    }
}
