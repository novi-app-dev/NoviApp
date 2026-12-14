using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Cancelling a ride, shared by the dispatcher (RidesController) and the customer in a chat bot. User rule: only while
/// Ordered / Assigning / Assigned (never with the passenger in the car); a waiting offer to a driver is withdrawn.
/// </summary>
public class RideCancel(TaxiDbContext db, RideOfferService offers, DispatchNotifier notify)
{
    public static bool CanCancel(RideStatus s) => s is RideStatus.Ordered or RideStatus.Assigning or RideStatus.Assigned;

    /// <summary>False when the ride can't be cancelled any more (status). userId NULL = the customer (chat).</summary>
    public async Task<bool> CancelAsync(Ride r, int? userId, string? reason)
    {
        if (!CanCancel(r.Status)) return false;
        r.Status = RideStatus.Cancelled;
        r.CancelledAt = DateTime.UtcNow;
        r.CancelledById = userId;
        r.CancelReason = reason;
        var closed = await offers.CloseAsync(r.Id, OfferAnswer.Withdrawn);
        await db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        await offers.NotifyAsync(closed);
        return true;
    }
}
