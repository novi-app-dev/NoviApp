using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class CallTests(ApiFactory api)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task First_user_only_without_login()
    {
        var res = await api.Client().PostAsJsonAsync("/api/users",
            new { username = "intruder", fullName = "X", password = "test-password", roleId = 1 });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Incoming_call_pops_up_only_where_the_extension_rings_and_opens_on_answer()
    {
        var ext = Data.Next().ToString();
        var (majaId, majaToken) = await api.NewUserAsync(extension: ext);
        var (_, otherToken) = await api.NewUserAsync(extension: Data.Next().ToString());

        await using var maja = await api.HubAsync(majaToken);
        await using var other = await api.HubAsync(otherToken);
        var majaIncoming = Listen<JsonElement>(maja, "incomingCall");
        var majaAnswered = Listen<JsonElement>(maja, "callAnswered");
        var majaEnded = Listen<long>(maja, "callEnded");
        var otherIncoming = Listen<JsonElement>(other, "incomingCall");

        var pbx = api.PhoneSystem();
        var phone = Data.Phone();
        var call = await pbx.PostJsonAsync<JsonElement>("/api/calls/incoming", new { phone, extensions = new[] { ext } });
        var callId = call.GetProperty("callId").GetInt64();

        var pushed = await majaIncoming.WaitAsync(Wait);
        Assert.Equal(callId, pushed.GetProperty("callId").GetInt64());
        Assert.Equal("+386" + phone[1..], pushed.GetProperty("caller").GetProperty("phone").GetString());

        await pbx.PostAsJsonAsync($"/api/calls/{callId}/answered", new { extension = ext }).Ok();
        Assert.Equal(callId, (await majaAnswered.WaitAsync(Wait)).GetProperty("callId").GetInt64());
        var stored = await api.Client(majaToken).GetJsonAsync<JsonElement>($"/api/calls/{callId}");
        Assert.Equal(majaId, stored.GetProperty("answeredById").GetInt32());

        await pbx.PostAsJsonAsync($"/api/calls/{callId}/end", new { isSuccessful = true }).Ok();
        Assert.Equal(callId, await majaEnded.WaitAsync(Wait));

        // the other dispatcher's phone didn't ring: no pop-up there
        await Task.Delay(300);
        Assert.False(otherIncoming.IsCompleted);
    }

    [Fact]
    public async Task Call_with_no_known_extension_goes_to_everyone()
    {
        var (_, token) = await api.NewUserAsync();
        await using var hub = await api.HubAsync(token);
        var incoming = Listen<JsonElement>(hub, "incomingCall");

        var call = await api.PhoneSystem().PostJsonAsync<JsonElement>("/api/calls/incoming",
            new { phone = Data.Phone(), extensions = new[] { "no-such-ext" } });

        Assert.Equal(call.GetProperty("callId").GetInt64(), (await incoming.WaitAsync(Wait)).GetProperty("callId").GetInt64());
    }

    [Fact]
    public async Task Ride_from_a_call_is_linked_and_pushed()
    {
        var (_, token) = await api.NewUserAsync();
        await using var hub = await api.HubAsync(token);
        var changed = Listen<long>(hub, "rideChanged");

        var call = await api.PhoneSystem().PostJsonAsync<JsonElement>("/api/calls/incoming", new { phone = Data.Phone() });
        var callId = call.GetProperty("callId").GetInt64();
        var ride = await api.Client(token).PostJsonAsync<JsonElement>("/api/rides", new
        {
            callId, source = "Phone", pickupAddress = "Prešernov trg 1, Ljubljana", pickupLat = 46.0514, pickupLng = 14.506,
        });

        Assert.Equal(callId, ride.GetProperty("callId").GetInt64());
        Assert.Equal(ride.GetProperty("id").GetInt64(), await changed.WaitAsync(Wait));
    }

    [Fact]
    public async Task Ride_keeps_the_time_the_call_was_answered()
    {
        var (_, token) = await api.NewUserAsync();
        var staff = api.Client(token);
        var call = await api.PhoneSystem().PostJsonAsync<JsonElement>("/api/calls/incoming", new { phone = Data.Phone() });
        var callId = call.GetProperty("callId").GetInt64();
        await staff.PostAsync($"/api/calls/{callId}/answer", null).Ok();
        var answeredAt = (await staff.GetJsonAsync<JsonElement>($"/api/calls/{callId}")).GetProperty("answeredAt").GetDateTime();

        var ride = await staff.PostJsonAsync<JsonElement>("/api/rides", new
        {
            callId, source = "Phone", pickupAddress = "Prešernov trg 1, Ljubljana", pickupLat = 46.0514, pickupLng = 14.506,
        });
        Assert.Equal(answeredAt, ride.GetProperty("callAnsweredAt").GetDateTime(), TimeSpan.FromMilliseconds(1));

        // the call is gone after a month: the ride keeps the time
        await api.Client(api.AdminToken).DeleteAsync($"/api/calls/{callId}").Ok();
        var after = await staff.GetJsonAsync<JsonElement>($"/api/rides/{ride.GetProperty("id").GetInt64()}");
        Assert.Equal(JsonValueKind.Null, after.GetProperty("callId").ValueKind);
        Assert.Equal(answeredAt, after.GetProperty("callAnsweredAt").GetDateTime(), TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task Caller_lookup_counts_completed_rides()
    {
        var admin = api.Client(api.AdminToken);
        var phone = Data.Phone();
        var call = await api.PhoneSystem().PostJsonAsync<JsonElement>("/api/calls/incoming", new { phone });
        var lookup = $"/api/phone-numbers/lookup/{phone}";
        Assert.Equal(0, (await admin.GetJsonAsync<JsonElement>(lookup)).GetProperty("completedRides").GetInt32());

        // one ride from the call completed, one cancelled → 1 completed
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        var done = await admin.PostJsonAsync<JsonElement>("/api/rides", new
        {
            callId = call.GetProperty("callId").GetInt64(), source = "Phone", pickupAddress = "Prešernov trg 1, Ljubljana",
            pickupLat = 46.0514, pickupLng = 14.506,
        });
        await Data.CompleteAsync(admin, done.GetProperty("id").GetInt64(), driver.Id, vehicle.Id, 12m);
        var cancelled = await admin.PostJsonAsync<JsonElement>("/api/rides", new
        {
            source = "Phone", passengerPhone = phone, pickupAddress = "Prešernov trg 1, Ljubljana", pickupLat = 46.0514, pickupLng = 14.506,
        });
        await admin.PostAsJsonAsync($"/api/rides/{cancelled.GetProperty("id").GetInt64()}/cancel", new { reason = "test" }).Ok();

        var info = await admin.GetJsonAsync<JsonElement>(lookup);
        Assert.Equal(1, info.GetProperty("completedRides").GetInt32());
        Assert.Equal(1, info.GetProperty("callCount").GetInt32());
    }

    [Fact]
    public async Task Only_the_phone_system_reports_who_answered()
    {
        var ext = Data.Next().ToString();
        var (_, token) = await api.NewUserAsync(extension: ext);
        var call = await api.PhoneSystem().PostJsonAsync<JsonElement>("/api/calls/incoming", new { phone = Data.Phone() });
        var callId = call.GetProperty("callId").GetInt64();

        var res = await api.Client(token).PostAsJsonAsync($"/api/calls/{callId}/answered", new { extension = ext });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        res = await api.Client(token).PostAsJsonAsync($"/api/calls/{callId}/ringing", new { extensions = new[] { ext } });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Editing_a_user_keeps_the_extension_unless_it_is_sent()
    {
        var ext = Data.Next().ToString();
        var (id, _) = await api.NewUserAsync(extension: ext);
        var admin = api.Client(api.AdminToken);
        var user = await admin.GetJsonAsync<JsonElement>($"/api/users/{id}");
        var name = user.GetProperty("username").GetString();

        await admin.PutAsJsonAsync($"/api/users/{id}", new { username = name, fullName = "Renamed", roleId = 3 }).Ok();
        Assert.Equal(ext, (await admin.GetJsonAsync<JsonElement>($"/api/users/{id}")).GetProperty("extension").GetString());

        await admin.PutAsJsonAsync($"/api/users/{id}", new { username = name, fullName = "Renamed", roleId = 3, extension = "" }).Ok();
        Assert.Equal(JsonValueKind.Null, (await admin.GetJsonAsync<JsonElement>($"/api/users/{id}")).GetProperty("extension").ValueKind);
    }

    /// <summary>Completes with the first message of that name.</summary>
    private static Task<T> Listen<T>(HubConnection hub, string method)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<T>(method, v => tcs.TrySetResult(v));
        return tcs.Task;
    }
}
