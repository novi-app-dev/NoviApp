using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Services;

/// <summary>What the rating page shows (times local).</summary>
public record RatingFormDto(long RideId, DateTime? RideAt, string? Pickup, string? Destination, string? Driver,
    string? IssuerName, bool HasLogo, string Language, int? Stars, string? Comment);

public record RatingSaved(long RideId, int Stars);

/// <summary>A rating as the screens show it.</summary>
public record RatingDto(long Id, long RideId, int Stars, string? Comment, int? DriverId, string? Driver, DateTime CreatedAt);

public record DriverRatingsDto(decimal? Average, int Count, List<RatingDto> Recent);

/// <param name="ByStars">Count per stars, index 0 = 1 star … 4 = 5 stars.</param>
public record RatingStatsDto(decimal? Average, int Count, int[] ByStars, List<RatingDto> Low);

/// <summary>
/// Ride ratings from the link in the ride-end email (user's choice: stars + comment, driver average, dashboard,
/// alert on 1–2 stars). The link carries a time-limited Data Protection token over the ride_emails id (7 days); the
/// page opens with the clicked stars preselected and only saves on Send (mail scanners open links by themselves).
/// </summary>
public class RideRatings(TaxiDbContext db, HistoryDbContext history, IDataProtectionProvider protection,
    DispatchNotifier notifier, IConfiguration config)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromDays(7);

    private ITimeLimitedDataProtector Protector =>
        protection.CreateProtector("TaxiDispatch.RideRating").ToTimeLimitedDataProtector();

    /// <summary>Public address of the API (App:PublicUrl, e.g. https://taxi.example.si); null = no rating links.</summary>
    public string? PublicUrl => config["App:PublicUrl"] is { Length: > 0 } url ? url.TrimEnd('/') : null;

    public string Token(long rideEmailId) => Protector.Protect(rideEmailId.ToString(), LinkLifetime);

    /// <summary>The page link for one star value; null when App:PublicUrl is not set.</summary>
    public string? Link(long rideEmailId, int stars, string lang) => PublicUrl is { } url
        ? $"{url}/rate?t={Uri.EscapeDataString(Token(rideEmailId))}&stars={stars}&lang={lang}"
        : null;

    /// <summary>The ride_emails id in the token; null when it is wrong or expired.</summary>
    public long? EmailIdFrom(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        try
        {
            return long.TryParse(Protector.Unprotect(token.Trim()), out var id) ? id : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public async Task<RatingFormDto?> FormAsync(string? token, CancellationToken ct)
    {
        if (EmailIdFrom(token) is not { } emailId) return null;
        var email = await db.RideEmails.AsNoTracking().FirstOrDefaultAsync(e => e.Id == emailId, ct);
        if (email is null) return null;
        var ride = await RideAsync(email.RideId, ct);
        var rating = await db.RideRatings.AsNoTracking().FirstOrDefaultAsync(r => r.RideEmailId == emailId, ct);
        var issuer = await db.InvoiceSetup.AsNoTracking().Select(i => new { i.IssuerName, HasLogo = i.Logo != null })
            .FirstOrDefaultAsync(ct);
        return new RatingFormDto(email.RideId, ride?.At is { } at ? ToLocal(at) : null,
            TextCase.Nice(ride?.Pickup, email.Language), TextCase.Nice(ride?.Destination, email.Language),
            TextCase.Nice(ride?.DriverFirstName, email.Language), issuer?.IssuerName, issuer?.HasLogo ?? false, email.Language, rating?.Stars, rating?.Comment);
    }

    /// <summary>Saves or changes the rating of the email; null = the link is wrong or expired.</summary>
    public async Task<RatingSaved?> SaveAsync(string? token, int stars, string? comment, CancellationToken ct)
    {
        if (EmailIdFrom(token) is not { } emailId) return null;
        var email = await db.RideEmails.AsNoTracking().FirstOrDefaultAsync(e => e.Id == emailId, ct);
        if (email is null) return null;
        var now = DateTime.UtcNow;
        var rating = await db.RideRatings.FirstOrDefaultAsync(r => r.RideEmailId == emailId, ct);
        var wasLow = rating is { Stars: <= RideRating.LowStars };
        if (rating is null)
        {
            var ride = await RideAsync(email.RideId, ct);
            db.RideRatings.Add(rating = new RideRating
            {
                RideId = email.RideId, RideEmailId = emailId, DriverId = ride?.DriverId, CreatedAt = now,
            });
        }
        rating.Stars = (short)stars;
        rating.Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()[..Math.Min(comment.Trim().Length, RideRating.MaxComment)];
        rating.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        // a new low rating (or one turned low): the supervisors get an alert
        if (stars <= RideRating.LowStars && !wasLow)
            await notifier.RideRated(await ToDtoAsync(rating, ct));
        return new RatingSaved(rating.RideId, stars);
    }

    public async Task<DriverRatingsDto> DriverAsync(int driverId, CancellationToken ct)
    {
        var all = db.RideRatings.AsNoTracking().Where(r => r.DriverId == driverId);
        var count = await all.CountAsync(ct);
        var average = count == 0 ? (decimal?)null : Math.Round((decimal)await all.AverageAsync(r => (double)r.Stars, ct), 1);
        var recent = await Dtos(all.OrderByDescending(r => r.UpdatedAt).Take(10)).ToListAsync(ct);
        return new DriverRatingsDto(average, count, recent);
    }

    /// <summary>Ratings given in [fromUtc, toUtc): average, count per stars and the low ones (newest first, max 50).</summary>
    public async Task<RatingStatsDto> StatsAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var all = db.RideRatings.AsNoTracking().Where(r => r.CreatedAt >= fromUtc && r.CreatedAt < toUtc);
        var counts = await all.GroupBy(r => r.Stars).Select(g => new { Stars = g.Key, Count = g.Count() }).ToListAsync(ct);
        var byStars = new int[RideRating.MaxStars];
        foreach (var c in counts) byStars[c.Stars - 1] = c.Count;
        var count = byStars.Sum();
        decimal? average = count == 0 ? null : Math.Round((decimal)counts.Sum(c => c.Stars * c.Count) / count, 1);
        var low = await Dtos(all.Where(r => r.Stars <= RideRating.LowStars).OrderByDescending(r => r.CreatedAt).Take(50))
            .ToListAsync(ct);
        return new RatingStatsDto(average, count, byStars, low);
    }

    private IQueryable<RatingDto> Dtos(IQueryable<RideRating> q) =>
        q.Select(r => new RatingDto(r.Id, r.RideId, r.Stars, r.Comment, r.DriverId,
            r.Driver != null ? r.Driver.Name + " " + r.Driver.Surname : null, r.CreatedAt));

    private async Task<RatingDto> ToDtoAsync(RideRating r, CancellationToken ct) =>
        await Dtos(db.RideRatings.AsNoTracking().Where(x => x.Id == r.Id)).FirstAsync(ct);

    private record RideInfo(DateTime At, string? Pickup, string? Destination, int? DriverId, string? DriverFirstName);

    /// <summary>
    /// Stars from the buttons a chat bot sends after the ride, or (stars null) the comment typed after them; one rating
    /// per ride and chat, changeable. Null = no such ride, or a comment before any stars.
    /// </summary>
    public async Task<RatingSaved?> SaveChatAsync(long rideId, long chatSessionId, int? stars, string? comment, CancellationToken ct)
    {
        if (stars is < RideRating.MinStars or > RideRating.MaxStars) return null;
        var now = DateTime.UtcNow;
        var rating = await db.RideRatings.FirstOrDefaultAsync(r => r.RideId == rideId && r.ChatSessionId == chatSessionId, ct);
        if (rating is null)
        {
            if (stars is null || await RideAsync(rideId, ct) is not { } ride) return null;
            db.RideRatings.Add(rating = new RideRating
            {
                RideId = rideId, ChatSessionId = chatSessionId, DriverId = ride.DriverId, CreatedAt = now, Stars = (short)stars,
            });
        }
        var wasLow = db.Entry(rating).State != EntityState.Added && rating.Stars <= RideRating.LowStars;
        if (stars is { } s) rating.Stars = (short)s;
        if (comment is not null)
            rating.Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()[..Math.Min(comment.Trim().Length, RideRating.MaxComment)];
        rating.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        if (rating.Stars <= RideRating.LowStars && !wasLow)
            await notifier.RideRated(await ToDtoAsync(rating, ct));
        return new RatingSaved(rating.RideId, rating.Stars);
    }

    /// <summary>The rated ride, live or archived.</summary>
    private async Task<RideInfo?> RideAsync(long rideId, CancellationToken ct)
    {
        var live = await db.Rides.AsNoTracking().Where(r => r.Id == rideId)
            .Select(r => new RideInfo(r.PickedUpAt ?? r.CreatedAt, r.PickupAddress, r.DestinationAddress, r.DriverId,
                r.Driver != null ? r.Driver.Name : null))
            .FirstOrDefaultAsync(ct);
        if (live is not null) return live;
        var h = await history.Rides.AsNoTracking().Where(r => r.Id == rideId)
            .Select(r => new { At = r.PickedUpAt ?? r.CreatedAt, r.PickupAddress, r.DestinationAddress, r.DriverId })
            .FirstOrDefaultAsync(ct);
        if (h is null) return null;
        var first = h.DriverId is { } id ? await db.Drivers.Where(d => d.Id == id).Select(d => d.Name).FirstOrDefaultAsync(ct) : null;
        return new RideInfo(h.At, h.PickupAddress, h.DestinationAddress, h.DriverId, first);
    }

    private string TimeZone => config["Stats:TimeZone"] is { Length: > 0 } name ? name : "Europe/Ljubljana";

    private DateTime ToLocal(DateTime utc) => TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone)
        ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)
        : utc;

    /// <summary>Local midnight of a date as UTC (Stats:TimeZone).</summary>
    public DateTime DayStartUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var tz)
            ? TimeZoneInfo.ConvertTimeToUtc(local, tz)
            : DateTime.SpecifyKind(local, DateTimeKind.Utc);
    }
}
