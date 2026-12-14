using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Services.Bots;

namespace TaxiDispatch.Api.Controllers;

/// <summary>"Where is my car" page data (/track, anonymous, token from the chat's car-assigned message).</summary>
[ApiController]
[Route("api/track")]
[AllowAnonymous]
public class TrackController(RideTracking tracking) : ControllerBase
{
    /// <summary>The ride's stage, car position, route legs and minutes until it arrives; 410 when the link is no longer valid.</summary>
    [HttpGet]
    public async Task<ActionResult<TrackDto>> Get([FromQuery] string? t, CancellationToken ct)
    {
        if (tracking.RideIdFrom(t) is not { } rideId || await tracking.GetAsync(rideId, ct) is not { } dto)
            return Problem(statusCode: StatusCodes.Status410Gone, title: "This tracking link is no longer valid");
        Response.Headers.CacheControl = "no-store";
        return dto;
    }
}
