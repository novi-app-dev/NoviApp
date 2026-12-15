using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Mail;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// The ride steps after a car is assigned (arrived, picked up, completed, no-show), shared by the dispatcher
/// (RidesController) and the driver app (DriverAppController, user's choice: drivers move their rides on themselves).
/// Each method checks the status, saves, closes the offer and pushes the change. It returns null when done, else the
/// 409 title ("A ride with status … can't be …").
/// </summary>
public class RideSteps(TaxiDbContext db, RideOfferService offers, DispatchNotifier notify)
{
    /// <summary>How long the driver waits at the pickup before he may report a no-show from the app.</summary>
    public static readonly TimeSpan NoShowWait = TimeSpan.FromMinutes(5);

    public static string WrongState(Ride r, string action) =>
        $"A ride with status {SnakeCaseEnumConverter<RideStatus>.ToDb(r.Status)} can't be {action}";

    /// <summary>The driver is at the pickup (app). Assigned rides only; a second tap keeps the first time.</summary>
    public async Task<string?> ArrivedAsync(Ride r)
    {
        if (r.Status != RideStatus.Assigned) return WrongState(r, "marked as arrived");
        if (r.ArrivedAt is not null) return null;
        r.ArrivedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return null;
    }

    /// <summary>Passenger in the car. Also from assigning: the pickup confirms an unconfirmed offer.</summary>
    public async Task<string?> PickupAsync(Ride r)
    {
        if (!Ride.CarStatuses.Contains(r.Status)) return WrongState(r, "picked up");
        r.Status = RideStatus.PickedUp;
        r.PickedUpAt = DateTime.UtcNow;
        var closed = await offers.CloseAsync(r.Id, OfferAnswer.Accepted);
        await db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        await offers.NotifyAsync(closed);
        return null;
    }

    /// <summary>
    /// Ends the ride (load it with its Tariff). Final km default to the route km; the final price is computed from the
    /// tariff unless sent. Freezes the payment terms and queues the ride email in the same save.
    /// </summary>
    public async Task<string?> CompleteAsync(Ride r, decimal? finalPrice, decimal? finalDistanceKm = null, int? waitMinutes = null)
    {
        if (r.Status != RideStatus.PickedUp) return WrongState(r, "completed");
        r.Status = RideStatus.Completed;
        r.CompletedAt = DateTime.UtcNow;
        r.FinalDistanceKm = finalDistanceKm ?? r.RouteDistanceKm;
        r.WaitMinutes = waitMinutes;
        decimal? computedFull = null;
        if (finalPrice is null && r.FinalDistanceKm is { } km)
        {
            r.FinalPrice = PriceCalculator.Final(r.Tariff, km, waitMinutes ?? 0, r.DiscountPercent);
            computedFull = PriceCalculator.FullFinal(r.Tariff, km, waitMinutes ?? 0);
        }
        else r.FinalPrice = finalPrice;
        // payment terms frozen now: monthly payment = 0 %, else the driver's own % else the global default; VAT + amounts
        await RidePayment.ApplyAsync(db, r, computedFull, freeze: true);
        // the company / app user gets the ride email (sent in the background, saved together with the completion)
        await RideEmailService.QueueAsync(db, r);
        await db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return null;
    }

    /// <summary>The passenger didn't come. userId = the dispatcher (null = the driver in the app).</summary>
    public async Task<string?> NoShowAsync(Ride r, int? userId)
    {
        if (!Ride.CarStatuses.Contains(r.Status)) return WrongState(r, "marked as no-show");
        r.Status = RideStatus.NoShow;
        r.CancelledAt = DateTime.UtcNow;
        r.CancelledById = userId;
        r.CancelReason = "No show";
        var closed = await offers.CloseAsync(r.Id, OfferAnswer.Accepted); // the car went there
        await db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        await offers.NotifyAsync(closed);
        return null;
    }
}
