using Microsoft.AspNetCore.SignalR;
using TaxiDispatch.Api.Hubs;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Sends live events to the dispatcher screens (<see cref="DispatchHub"/>). A failed push is logged and never fails
/// the request: the screens still poll as a fallback.
/// </summary>
public class DispatchNotifier(IHubContext<DispatchHub> hub, IHubContext<DriverHub> drivers, ILogger<DispatchNotifier> log)
{
    /// <summary>A message was sent or read: the call centers refresh the conversations (message = the new one, or null).</summary>
    public Task MessagesChanged(int driverId, object? message) => Send(hub.Clients.All, "messagesChanged", driverId, message);

    /// <summary>A message from the call center to the driver's app.</summary>
    public Task MessageToDriver(int driverId, object message) =>
        Send(drivers.Clients.Group(DriverHub.DriverGroup(driverId)), "message", message);

    /// <summary>A dispatcher ended the driver's shift: the driver app goes back to the car login.</summary>
    public Task ShiftEnded(int driverId, long shiftId) =>
        Send(drivers.Clients.Group(DriverHub.DriverGroup(driverId)), "shiftEnded", shiftId);

    /// <summary>A ride was offered to the driver (DriverOfferDto): the app shows Accept / Decline.</summary>
    public Task OfferToDriver(int driverId, object offer) =>
        Send(drivers.Clients.Group(DriverHub.DriverGroup(driverId)), "offer", offer);

    /// <summary>The driver's offer ended (accepted / declined / timeout / withdrawn): the app drops it.</summary>
    public Task OfferClosed(int driverId, long offerId, long rideId, string answer) =>
        Send(drivers.Clients.Group(DriverHub.DriverGroup(driverId)), "offerClosed", offerId, rideId, answer);

    /// <summary>A driver answered an offer (or let it time out): the call centers show declines / timeouts.</summary>
    public Task RideOfferAnswered(object e) => Send(hub.Clients.All, "rideOfferAnswered", e);

    /// <summary>A customer gave a ride 1–2 stars (RatingDto): supervisors / admins see an alert in the call center.</summary>
    public Task RideRated(object rating) => Send(hub.Clients.All, "rideRated", rating);

    /// <summary>
    /// A ride changed: the call centers refresh, and the driver apps get "ride" (only the id) so the one whose ride it
    /// is (or was: unassigned, cancelled) reloads its current rides.
    /// </summary>
    public async Task RideChanged(long rideId)
    {
        await Send(hub.Clients.All, "rideChanged", rideId);
        await Send(drivers.Clients.All, "ride", rideId);
    }

    public Task UnitsChanged() => Send(hub.Clients.All, "unitsChanged");

    /// <summary>A call is ringing: to the users whose extension rings, or to everyone when none matched.</summary>
    public Task IncomingCall(IReadOnlyCollection<int> userIds, object call) =>
        Send(Targets(userIds), "incomingCall", call);

    /// <summary>The PBX says this user picked up: their call center opens the order form.</summary>
    public Task CallAnswered(int userId, object call) =>
        Send(hub.Clients.Group(DispatchHub.UserGroup(userId)), "callAnswered", call);

    /// <summary>Someone picked up: the other screens drop the pop-up.</summary>
    public Task CallTaken(long callId, int userId) => Send(hub.Clients.All, "callTaken", callId, userId);

    public Task CallEnded(long callId) => Send(hub.Clients.All, "callEnded", callId);

    private IClientProxy Targets(IReadOnlyCollection<int> userIds) =>
        userIds.Count == 0 ? hub.Clients.All : hub.Clients.Groups(userIds.Select(DispatchHub.UserGroup).ToList());

    private async Task Send(IClientProxy to, string method, params object?[] args)
    {
        try
        {
            await to.SendCoreAsync(method, args);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Live push {Method} failed", method);
        }
    }
}
