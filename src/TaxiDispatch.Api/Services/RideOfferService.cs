using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Ride offers to drivers (ride_offers). User's choices: assigning a car offers the ride to its driver (pushed to the
/// driver app); the driver accepts (→ assigned) or declines (→ back to Ordered, the call center gets an alert); a driver
/// logged in to a car (running shift) who doesn't answer within RideOfferTimeoutSeconds is treated like a decline
/// (answer timeout). Drivers without the app (no running shift) keep waiting for the dispatcher's "Driver confirmed".
/// </summary>
public class RideOfferService(TaxiDbContext db, DispatchNotifier notify, ILogger<RideOfferService> log)
{
    public const int DefaultTimeoutSeconds = 30;

    public static async Task<int> TimeoutSecondsAsync(TaxiDbContext db) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.RideOfferTimeoutSeconds).Select(s => s.Value).FirstOrDefaultAsync()
            is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : DefaultTimeoutSeconds;

    /// <summary>The ride goes back to "waiting for a car": no driver, car, assign time or distance.</summary>
    public static void BackToOrdered(Ride r)
    {
        r.Status = RideStatus.Ordered;
        r.DriverId = r.VehicleId = null;
        r.AssignedAt = null;
        r.ArrivedAt = null;
        r.AssignDistanceM = null;
    }

    /// <summary>Closes the ride's waiting offer (if any) with this answer. Saved with the caller's SaveChanges.</summary>
    public async Task<RideOffer?> CloseAsync(long rideId, OfferAnswer answer)
    {
        var o = await db.RideOffers.FirstOrDefaultAsync(x => x.RideId == rideId && x.Answer == null);
        if (o is null) return null;
        o.Answer = answer;
        o.AnsweredAt = Max(DateTime.UtcNow, o.OfferedAt);
        return o;
    }

    /// <summary>A new waiting offer for the ride's driver + car (close the old one and save first).</summary>
    public RideOffer Open(Ride r)
    {
        var o = new RideOffer { RideId = r.Id, DriverId = r.DriverId!.Value, VehicleId = r.VehicleId, OfferedAt = DateTime.UtcNow };
        db.RideOffers.Add(o);
        return o;
    }

    /// <summary>After saving: tells the drivers' apps (offer closed / new offer) and the call centers (driver's answer).</summary>
    public async Task NotifyAsync(RideOffer? closed, RideOffer? opened = null)
    {
        if (closed?.Answer is { } answer)
        {
            var name = answer.ToString(); // as the JSON enums: Accepted, Declined, Timeout, Withdrawn
            await notify.OfferClosed(closed.DriverId, closed.Id, closed.RideId, name);
            if (answer != OfferAnswer.Withdrawn)
            {
                var driver = await db.Drivers.Where(d => d.Id == closed.DriverId)
                    .Select(d => d.Name + " " + d.Surname).FirstOrDefaultAsync();
                await notify.RideOfferAnswered(new RideOfferEvent(closed.RideId, closed.DriverId, driver, name));
            }
        }
        if (opened is not null && (await DriverOffersAsync(opened.DriverId, opened.Id)).FirstOrDefault() is { } dto)
            await notify.OfferToDriver(opened.DriverId, dto);
    }

    /// <summary>
    /// The driver's answer in the app. Accept → assigned; decline → back to Ordered. Null error = done; otherwise
    /// (status code, title): 404 not the driver's offer, 409 already answered / taken back.
    /// </summary>
    public async Task<(int Status, string? Error)> AnswerAsync(int driverId, long offerId, bool accept)
    {
        var o = await db.RideOffers.FirstOrDefaultAsync(x => x.Id == offerId && x.DriverId == driverId);
        if (o is null) return (404, "Offer not found");
        var r = o.Answer is null ? await db.Rides.FindAsync(o.RideId) : null;
        if (r is null || r.Status != RideStatus.Assigning || r.DriverId != driverId)
            return (409, "This offer is no longer open");

        o.Answer = accept ? OfferAnswer.Accepted : OfferAnswer.Declined;
        o.AnsweredAt = Max(DateTime.UtcNow, o.OfferedAt);
        if (accept) r.Status = RideStatus.Assigned;
        else BackToOrdered(r);
        await db.SaveChangesAsync(); // a dispatcher change at the same moment → concurrency 409 (rides.xmin)
        await notify.RideChanged(r.Id);
        await NotifyAsync(o);
        return (200, null);
    }

    /// <summary>
    /// Offers waiting longer than the timeout to drivers with a running shift end as timeout; their rides go back to
    /// Ordered. Returns how many expired. <paramref name="at"/> = now (tests).
    /// </summary>
    public async Task<int> ExpireAsync(DateTime? at = null)
    {
        var seconds = await TimeoutSecondsAsync(db);
        if (seconds <= 0) return 0;
        var now = at ?? DateTime.UtcNow;
        var limit = now.AddSeconds(-seconds);
        var due = await db.RideOffers
            .Where(o => o.Answer == null && o.OfferedAt <= limit && db.DriverShifts.Any(s => s.DriverId == o.DriverId && s.EndedAt == null))
            .Select(o => o.Id).ToListAsync();

        var expired = 0;
        foreach (var id in due)
        {
            try
            {
                var o = await db.RideOffers.SingleAsync(x => x.Id == id);
                if (o.Answer is not null) continue;
                o.Answer = OfferAnswer.Timeout;
                o.AnsweredAt = Max(now, o.OfferedAt);
                var r = await db.Rides.FindAsync(o.RideId);
                var back = r is { Status: RideStatus.Assigning } && r.DriverId == o.DriverId;
                if (back) BackToOrdered(r!);
                await db.SaveChangesAsync();
                if (back) await notify.RideChanged(o.RideId);
                await NotifyAsync(o);
                expired++;
            }
            catch (DbUpdateException ex)
            {
                // the driver or a dispatcher answered at the same moment: theirs wins
                log.LogInformation(ex, "Offer {OfferId} changed while timing out", id);
                db.ChangeTracker.Clear();
            }
        }
        return expired;
    }

    /// <summary>The driver's waiting offers (or this one offer, any state) with what the app shows.</summary>
    public async Task<List<DriverOfferDto>> DriverOffersAsync(int driverId, long? offerId = null)
    {
        var query = from o in db.RideOffers
                    join r in db.Rides on o.RideId equals r.Id
                    where o.DriverId == driverId && (offerId == null ? o.Answer == null : o.Id == offerId)
                    orderby o.OfferedAt
                    select new DriverOfferDto(o.Id, o.RideId, o.OfferedAt, null, o.Answer, o.AnsweredAt,
                        o.Vehicle == null ? null : o.Vehicle.VehicleNumber,
                        r.PickupAddress, r.PickupLat, r.PickupLng, r.DestinationAddress, r.DestinationLat, r.DestinationLng,
                        r.Stops.OrderBy(s => s.Position).Select(s => new RideStopDto(s.Address, s.Lat, s.Lng)).ToList(),
                        r.PickupAt, r.Passengers, r.PassengerName,
                        o.Answer == OfferAnswer.Accepted ? r.PassengerPhone : null, // the phone only once the ride is his
                        r.Note, r.PaymentType == null ? null : r.PaymentType.Name,
                        r.EstimatedPriceMin, r.EstimatedPriceMax, r.RouteDistanceKm, r.RouteDurationMin,
                        r.Categories.Select(c => c.Category.Name).ToList());
        var list = await query.ToListAsync();
        if (list.Count == 0) return list;

        var seconds = await TimeoutSecondsAsync(db);
        var timed = seconds > 0 && await db.DriverShifts.AnyAsync(s => s.DriverId == driverId && s.EndedAt == null);
        return list.Select(d => d.Answer is null && timed ? d with { ExpiresAt = d.OfferedAt.AddSeconds(seconds) } : d).ToList();
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}

/// <summary>Pushed to the call centers when a driver answered an offer (accepted / declined / timeout).</summary>
public record RideOfferEvent(long RideId, int DriverId, string? Driver, string Answer);

/// <summary>A ride offered to the driver, as the driver app shows it.</summary>
/// <param name="ExpiresAt">When the offer times out (null = no timeout: no running shift or the timeout is off).</param>
/// <param name="PassengerPhone">Only once the driver accepted.</param>
public record DriverOfferDto(long Id, long RideId, DateTime OfferedAt, DateTime? ExpiresAt, OfferAnswer? Answer, DateTime? AnsweredAt,
    string? Vehicle, string PickupAddress, decimal? PickupLat, decimal? PickupLng,
    string? DestinationAddress, decimal? DestinationLat, decimal? DestinationLng, List<RideStopDto> Stops,
    DateTime? PickupAt, short Passengers, string? PassengerName, string? PassengerPhone, string? Note, string? PaymentType,
    decimal? EstimatedPriceMin, decimal? EstimatedPriceMax, decimal? RouteDistanceKm, int? RouteDurationMin,
    List<string> SpecialRequests);

/// <summary>Times out unanswered offers every 5 s (RideOffers:TimeoutCheck = false turns it off).</summary>
public class RideOfferTimeoutService(IServiceScopeFactory scopes, IConfiguration config, ILogger<RideOfferTimeoutService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("RideOffers:TimeoutCheck", true)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<RideOfferService>().ExpireAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Timing out ride offers failed");
            }
        }
    }
}
