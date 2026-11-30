using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Hubs;

/// <summary>
/// Live push to the driver app (/api/hubs/driver, driver token as ?access_token=). Clients only listen; replies go
/// through POST /api/driver/messages. Events: message(DriverMessageDto) = a new message from the call center,
/// shiftEnded(shiftId) = a dispatcher ended the driver's shift, offer(DriverOfferDto) = a ride offered to the driver
/// (answer via POST /api/driver/offers/{id}/accept|decline), offerClosed(offerId, rideId, answer) = the offer ended.
/// Each connection joins "driver:{id}".
/// </summary>
[Authorize(Policy = Policies.Driver)]
public class DriverHub : Hub
{
    public const string Path = "/api/hubs/driver";

    public static string DriverGroup(int driverId) => $"driver:{driverId}";

    public override async Task OnConnectedAsync()
    {
        if (int.TryParse(Context.User?.FindFirst(Claims.UserId)?.Value, out var id))
            await Groups.AddToGroupAsync(Context.ConnectionId, DriverGroup(id));
        await base.OnConnectedAsync();
    }
}
