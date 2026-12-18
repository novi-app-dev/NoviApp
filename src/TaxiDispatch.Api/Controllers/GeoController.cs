using System.Globalization;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Address search (Nominatim) and driving routes (OSRM) for the dispatcher screen.</summary>
public class GeoController(TaxiDbContext db, NominatimClient nominatim, OsrmClient osrm) : ApiControllerBase(db)
{
    /// <summary>
    /// Address autocomplete: saved places (POIs, category "poi") first — exact title, then titles starting with the text,
    /// then shorter ones — then Nominatim addresses (Slovenia only) to fill the list (user's choice). Up to 4 POIs; the map
    /// adds at least 2 when it finds any. Empty list when nothing matches.
    /// </summary>
    [HttpGet("search")]
    [Authorize(Policy = Policies.AnyUser)]
    public Task<List<GeoPlace>> Search([Required, MinLength(3)] string q, int limit = 5, CancellationToken ct = default) =>
        SearchPlacesAsync(Db, nominatim, q, limit, ct);

    /// <summary>The address search behind <see cref="Search"/>, also used by the chat bots.</summary>
    public static async Task<List<GeoPlace>> SearchPlacesAsync(TaxiDbContext db, NominatimClient nominatim, string q, int limit,
        CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, 20);
        var map = nominatim.SearchAsync(q, limit, ct);   // HTTP, runs while the database answers
        var text = q.Trim();
        var upper = text.ToUpper();
        var pois = await PoisController.Search(db.Pois.AsNoTracking(), text)
            .OrderByDescending(p => p.Title.ToUpper() == upper)
            .ThenByDescending(p => p.Title.ToUpper().StartsWith(upper))
            .ThenBy(p => p.Title.Length).ThenBy(p => p.Title)
            .Take(Math.Min(4, limit))
            .Select(p => new GeoPlace(p.Title, p.Lat, p.Lng, "poi", null))
            .ToListAsync(ct);
        var places = await map;
        return [.. pois, .. places.Take(Math.Max(limit - pois.Count, 2))];
    }

    /// <summary>
    /// Saved places (POIs) closest to a point clicked on the map (user's choice: 5 within 300 m), nearest first.
    /// Box filter on the (lat, lng) index, then flat-earth distance — exact enough at a few hundred metres.
    /// </summary>
    [HttpGet("nearby")]
    [Authorize(Policy = Policies.AnyUser)]
    public async Task<List<NearbyPlace>> Nearby([Range(-89, 89)] double lat, [Range(-180, 180)] double lng,
        int limit = 5, int radius = 300, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 10);
        radius = Math.Clamp(radius, 1, 1000);
        const double metresPerDegree = 111_320;
        var kx = Math.Cos(lat * Math.PI / 180);                 // a degree of longitude is shorter away from the equator
        var dLat = radius / metresPerDegree;
        var dLng = dLat / kx;
        var near = await Db.Pois.AsNoTracking()
            .Where(p => p.Lat >= lat - dLat && p.Lat <= lat + dLat && p.Lng >= lng - dLng && p.Lng <= lng + dLng)
            .Select(p => new { p.Title, p.Lat, p.Lng,
                D2 = (p.Lat - lat) * (p.Lat - lat) + (p.Lng - lng) * kx * ((p.Lng - lng) * kx) })
            .OrderBy(p => p.D2).ThenBy(p => p.Title)
            .Take(limit * 2)                                    // the box corners lie outside the circle
            .ToListAsync(ct);
        return [.. near
            .Select(p => new NearbyPlace(p.Title, p.Lat, p.Lng, "poi", (int)Math.Round(Math.Sqrt(p.D2) * metresPerDegree)))
            .Where(p => p.DistanceM <= radius)
            .Take(limit)];
    }

    [HttpGet("reverse")]
    [Authorize(Policy = Policies.AnyUser)]
    public async Task<ActionResult<GeoPlace>> Reverse([Range(-90, 90)] double lat, [Range(-180, 180)] double lng,
        CancellationToken ct = default) =>
        await nominatim.ReverseAsync(new GeoPoint(lat, lng), ct) is { } place ? place : NotFound();

    /// <summary>Driving distance (km) and time (minutes); shape=true adds the route line. 503 when routing is off or unavailable.</summary>
    [HttpGet("route")]
    [Authorize(Policy = Policies.AnyUser)]
    public async Task<ActionResult<GeoRoute>> Route([Range(-90, 90)] double fromLat, [Range(-180, 180)] double fromLng,
        [Range(-90, 90)] double toLat, [Range(-180, 180)] double toLng, bool shape = false, string? via = null,
        CancellationToken ct = default)
    {
        // via = stops on the way, "lat,lng;lat,lng" (at most RideStop.Max)
        var points = new List<GeoPoint> { new(fromLat, fromLng) };
        foreach (var part in (via ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var xy = part.Split(',');
            if (points.Count > RideStop.Max || xy.Length != 2
                || !double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) || lat is < -90 or > 90
                || !double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lng) || lng is < -180 or > 180)
                return Problem(statusCode: 400, title: "via must be up to 3 points as lat,lng;lat,lng");
            points.Add(new(lat, lng));
        }
        points.Add(new(toLat, toLng));
        return await osrm.RouteAsync(points, shape, ct) is { } route
            ? route
            : Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Routing is not available or no route was found");
    }
}
