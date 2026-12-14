using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Ride ratings: the customer's page (/rate, anonymous, token from the ride-end email) and the views for the staff
/// (driver average, dashboard).
/// </summary>
public class RatingsController(TaxiDbContext db, RideRatings ratings) : ApiControllerBase(db)
{
    private const string LinkGone = "This rating link is no longer valid";

    /// <summary>What the rating page shows (ride, existing rating). 410 when the link is wrong or older than 7 days.</summary>
    [AllowAnonymous]
    [HttpGet("form")]
    public async Task<ActionResult<RatingFormDto>> Form(string? t, CancellationToken ct) =>
        await ratings.FormAsync(t, ct) is { } form ? form : Problem(statusCode: 410, title: LinkGone);

    /// <summary>Saves the rating (again = changed). 410 when the link is no longer valid.</summary>
    [AllowAnonymous]
    [HttpPost]
    public async Task<ActionResult<RatingSaved>> Save(RatingRequest req, CancellationToken ct) =>
        await ratings.SaveAsync(req.T, req.Stars, req.Comment, ct) is { } saved ? saved : Problem(statusCode: 410, title: LinkGone);

    /// <summary>The company logo for the rating page (the one on the invoices); 404 when none.</summary>
    [AllowAnonymous]
    [HttpGet("logo")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Logo(CancellationToken ct)
    {
        var logo = await Db.InvoiceSetup.AsNoTracking().Select(i => new { i.Logo, i.LogoContentType }).FirstOrDefaultAsync(ct);
        return logo?.Logo is { Length: > 0 } bytes ? File(bytes, logo.LogoContentType ?? "image/png") : NotFound();
    }

    /// <summary>A driver's average stars, count and latest ratings.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("driver/{driverId:int}")]
    public Task<DriverRatingsDto> Driver(int driverId, CancellationToken ct) => ratings.DriverAsync(driverId, ct);

    /// <summary>Ratings given on local days from..to (inclusive, at most 366 days; default the last 7 days).</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("stats")]
    public async Task<ActionResult<RatingStatsDto>> Stats(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var end = to ?? DateOnly.FromDateTime(DateTime.Now);
        var start = from ?? end.AddDays(-6);
        if (start > end || end.DayNumber - start.DayNumber > 365)
            return Problem(statusCode: 400, title: "from must not be after to, and the period at most 366 days");
        return await ratings.StatsAsync(ratings.DayStartUtc(start), ratings.DayStartUtc(end.AddDays(1)), ct);
    }
}

public record RatingRequest(
    [Required] string T,
    [Range(RideRating.MinStars, RideRating.MaxStars)] int Stars,
    [MaxLength(RideRating.MaxComment)] string? Comment);
