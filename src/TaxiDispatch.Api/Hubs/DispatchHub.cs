using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Hubs;

/// <summary>
/// Live push to the dispatcher screens (/api/hubs/dispatch). Clients only listen; all changes go through the REST API.
/// Events: rideChanged(id), unitsChanged(), incomingCall(call), callAnswered(call), callEnded(callId).
/// Each connection joins "user:{id}" so a call can be sent to the dispatcher whose extension rings.
/// </summary>
[Authorize(Policy = Policies.Staff)]
public class DispatchHub : Hub
{
    public const string Path = "/api/hubs/dispatch";

    public static string UserGroup(int userId) => $"user:{userId}";

    public override async Task OnConnectedAsync()
    {
        if (int.TryParse(Context.User?.FindFirst(Claims.UserId)?.Value, out var id))
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(id));
        await base.OnConnectedAsync();
    }
}
