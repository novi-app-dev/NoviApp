using Microsoft.AspNetCore.SignalR;
using TaxiDispatch.Api.Hubs;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Sends live events to the dispatcher screens (<see cref="DispatchHub"/>). A failed push is logged and never fails
/// the request: the screens still poll as a fallback.
/// </summary>
public class DispatchNotifier(IHubContext<DispatchHub> hub, ILogger<DispatchNotifier> log)
{
    public Task RideChanged(long rideId) => Send(hub.Clients.All, "rideChanged", rideId);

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
