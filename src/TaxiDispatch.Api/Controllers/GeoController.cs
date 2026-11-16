using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Address search (Nominatim) and driving routes (OSRM) for the dispatcher screen.</summary>
public class GeoController(TaxiDbContext db, NominatimClient nominatim, OsrmClient osrm) : ApiControllerBase(db)
{
    /// <summary>Address autocomplete, Slovenia only. Empty list when nothing matches or geocoding is off.</summary>
    [HttpGet("search")]
    public async Task<List<GeoPlace>> Search([Required, MinLength(3)] string q, int limit = 5, CancellationToken ct = default) =>
        await nominatim.SearchAsync(q, limit, ct);

    [HttpGet("reverse")]
    public async Task<ActionResult<GeoPlace>> Reverse([Range(-90, 90)] double lat, [Range(-180, 180)] double lng,
        CancellationToken ct = default) =>
        await nominatim.ReverseAsync(new GeoPoint(lat, lng), ct) is { } place ? place : NotFound();

    /// <summary>Driving distance (km) and time (minutes); shape=true adds the route line. 503 when routing is off or unavailable.</summary>
    [HttpGet("route")]
    public async Task<ActionResult<GeoRoute>> Route([Range(-90, 90)] double fromLat, [Range(-180, 180)] double fromLng,
        [Range(-90, 90)] double toLat, [Range(-180, 180)] double toLng, bool shape = false, CancellationToken ct = default) =>
        await osrm.RouteAsync(new GeoPoint(fromLat, fromLng), new GeoPoint(toLat, toLng), shape, ct) is { } route
            ? route
            : Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Routing is not available or no route was found");
}
