using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Tests;

/// <summary>Drivers accept / decline offered rides in the driver app (ride_offers, timeout for drivers logged in to a car).</summary>
[Collection(ApiCollection.Name)]
public class RideOfferTests(ApiFactory api)
{
    private const string Password = "driver-pin-1";

    private HttpClient Staff => api.Client(api.AdminToken);

    /// <summary>A car + a driver with a password, logged in to the driver app (token), optionally logged in to the car (shift).</summary>
    private async Task<(int DriverId, int VehicleId, HttpClient App, string Token)> DriverAsync(bool shift = false)
    {
        var number = $"O{Data.Next()}";
        var car = await Staff.PostJsonAsync<IdDto>("/api/vehicles", new
        {
            registration = $"LJ O{Data.Next()}", vehicleNumber = number, make = "Skoda", model = "Octavia", seats = 4,
        });
        var phone = Data.Phone();
        var d = await Staff.PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "Offer", surname = $"Driver{Data.Next()}", driverNumber = $"O{Data.Next()}", phone, password = Password,
            defaultVehicleId = car.Id,
        });
        var login = await api.Client().PostAsJsonAsync("/api/driver/login", new { phone, password = Password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        var app = api.Client(token);
        if (shift) await app.PostAsJsonAsync("/api/driver/shift/start", new { vehicle = number, deviceId = "phone" }).Ok();
        return (d.Id, car.Id, app, token);
    }

    private async Task<JsonElement> RideAsync(long id) => await Staff.GetFromJsonAsync<JsonElement>($"/api/rides/{id}");

    private async Task<JsonElement> OfferOfAsync(HttpClient app, long rideId) =>
        (await app.GetFromJsonAsync<JsonElement>("/api/driver/offers")).EnumerateArray()
            .Single(o => o.GetProperty("rideId").GetInt64() == rideId);

    private static async Task<T> Within<T>(TaskCompletionSource<T> tcs) =>
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

    [Fact]
    public async Task The_driver_gets_the_offer_live_and_accepts_it()
    {
        var (driverId, carId, app, token) = await DriverAsync();
        await using var driverHub = await api.HubAsync(token, "/api/hubs/driver");
        var pushed = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        driverHub.On<JsonElement>("offer", o => pushed.TrySetResult(o));

        var ride = await Data.RideAsync(Staff, destination: "Kranj");
        await Staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId, vehicleId = carId }).Ok();

        var offer = await Within(pushed);
        Assert.Equal(ride.Id, offer.GetProperty("rideId").GetInt64());
        Assert.Equal("Kranj", offer.GetProperty("destinationAddress").GetString());
        var listed = await OfferOfAsync(app, ride.Id);
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("expiresAt").ValueKind); // not logged in to a car: no timeout
        var offerId = listed.GetProperty("id").GetInt64();

        var accepted = await app.PostAsync($"/api/driver/offers/{offerId}/accept", null);
        accepted.EnsureSuccessStatusCode();
        Assert.Equal("Accepted", (await accepted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("answer").GetString());
        Assert.Equal("Assigned", (await RideAsync(ride.Id)).GetProperty("status").GetString());
        Assert.Empty((await app.GetFromJsonAsync<JsonElement>("/api/driver/offers")).EnumerateArray());

        // answered once only
        Assert.Equal(HttpStatusCode.Conflict, (await app.PostAsync($"/api/driver/offers/{offerId}/decline", null)).StatusCode);
        var log = await Staff.GetFromJsonAsync<JsonElement>($"/api/rides/{ride.Id}/offers");
        Assert.Equal("Accepted", log.EnumerateArray().Single().GetProperty("answer").GetString());
    }

    [Fact]
    public async Task A_decline_sends_the_ride_back_and_tells_the_call_center()
    {
        var (driverId, carId, app, _) = await DriverAsync();
        var (_, dispatcherToken) = await api.NewUserAsync();
        await using var hub = await api.HubAsync(dispatcherToken);
        var told = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("rideOfferAnswered", e => told.TrySetResult(e));

        var ride = await Data.RideAsync(Staff);
        await Staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId, vehicleId = carId }).Ok();
        var offerId = (await OfferOfAsync(app, ride.Id)).GetProperty("id").GetInt64();
        await app.PostAsync($"/api/driver/offers/{offerId}/decline", null).Ok();

        var e = await Within(told);
        Assert.Equal(ride.Id, e.GetProperty("rideId").GetInt64());
        Assert.Equal("Declined", e.GetProperty("answer").GetString());
        var r = await RideAsync(ride.Id);
        Assert.Equal("Ordered", r.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("driverId").ValueKind);
        Assert.Equal("Declined", r.GetProperty("declinedOffer").GetProperty("answer").GetString());
        Assert.Equal(driverId, r.GetProperty("declinedOffer").GetProperty("driverId").GetInt32());

        // assigning again clears the board note
        await Staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId, vehicleId = carId }).Ok();
        Assert.Equal(JsonValueKind.Null, (await RideAsync(ride.Id)).GetProperty("declinedOffer").ValueKind);
    }

    [Fact]
    public async Task Another_car_or_a_cancel_withdraws_the_offer()
    {
        var first = await DriverAsync();
        var second = await DriverAsync();
        var ride = await Data.RideAsync(Staff);
        await Staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = first.DriverId, vehicleId = first.VehicleId }).Ok();
        var firstOffer = (await OfferOfAsync(first.App, ride.Id)).GetProperty("id").GetInt64();

        await Staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = second.DriverId, vehicleId = second.VehicleId }).Ok();
        Assert.Equal(HttpStatusCode.Conflict, (await first.App.PostAsync($"/api/driver/offers/{firstOffer}/accept", null)).StatusCode);
        // someone else's offer
        var secondOffer = (await OfferOfAsync(second.App, ride.Id)).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await first.App.PostAsync($"/api/driver/offers/{secondOffer}/accept", null)).StatusCode);

        await Staff.PostAsJsonAsync($"/api/rides/{ride.Id}/cancel", new { reason = "test" }).Ok();
        var answers = (await Staff.GetFromJsonAsync<JsonElement>($"/api/rides/{ride.Id}/offers")).EnumerateArray()
            .Select(o => o.GetProperty("answer").GetString()).ToList();
        Assert.Equal(["Withdrawn", "Withdrawn"], answers);
        Assert.Equal(HttpStatusCode.Conflict, (await second.App.PostAsync($"/api/driver/offers/{secondOffer}/accept", null)).StatusCode);
    }

    [Fact]
    public async Task Driver_confirmed_by_the_dispatcher_counts_as_accepted()
    {
        var (driverId, carId, app, _) = await DriverAsync();
        var ride = await Data.RideAsync(Staff);
        await Staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId, vehicleId = carId }).Ok();
        await Staff.PostAsync($"/api/rides/{ride.Id}/confirm", null).Ok();
        var log = await Staff.GetFromJsonAsync<JsonElement>($"/api/rides/{ride.Id}/offers");
        Assert.Equal("Accepted", log.EnumerateArray().Single().GetProperty("answer").GetString());
        Assert.Empty((await app.GetFromJsonAsync<JsonElement>("/api/driver/offers")).EnumerateArray());
    }

    [Fact]
    public async Task Unanswered_offers_time_out_only_for_drivers_logged_in_to_a_car()
    {
        var withApp = await DriverAsync(shift: true);
        var radio = await DriverAsync();
        var appRide = await Data.RideAsync(Staff);
        var radioRide = await Data.RideAsync(Staff);
        await Staff.PostAsJsonAsync($"/api/rides/{appRide.Id}/assign", new { driverId = withApp.DriverId, vehicleId = withApp.VehicleId }).Ok();
        await Staff.PostAsJsonAsync($"/api/rides/{radioRide.Id}/assign", new { driverId = radio.DriverId, vehicleId = radio.VehicleId }).Ok();

        var listed = await OfferOfAsync(withApp.App, appRide.Id);
        var offered = listed.GetProperty("offeredAt").GetDateTime();
        Assert.Equal(offered.AddSeconds(RideOfferService.DefaultTimeoutSeconds), listed.GetProperty("expiresAt").GetDateTime());

        using var scope = api.Services.CreateScope();
        var offers = scope.ServiceProvider.GetRequiredService<RideOfferService>();
        await offers.ExpireAsync(DateTime.UtcNow); // not yet
        Assert.Equal("Assigning", (await RideAsync(appRide.Id)).GetProperty("status").GetString());
        Assert.True(await offers.ExpireAsync(DateTime.UtcNow.AddMinutes(1)) >= 1);

        var r = await RideAsync(appRide.Id);
        Assert.Equal("Ordered", r.GetProperty("status").GetString());
        Assert.Equal("Timeout", r.GetProperty("declinedOffer").GetProperty("answer").GetString());
        Assert.Equal("Assigning", (await RideAsync(radioRide.Id)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Admin_sets_the_answer_time()
    {
        var admin = Staff;
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/settings/offers", new { timeoutSeconds = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/settings/offers", new { timeoutSeconds = 601 })).StatusCode);
        try
        {
            await admin.PutAsJsonAsync("/api/settings/offers", new { timeoutSeconds = 0 }).Ok();
            Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/settings/offers")).GetProperty("timeoutSeconds").GetInt32());
            using var scope = api.Services.CreateScope();
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<RideOfferService>().ExpireAsync(DateTime.UtcNow.AddHours(1)));

            var (_, dispatcherToken) = await api.NewUserAsync();
            Assert.Equal(HttpStatusCode.Forbidden,
                (await api.Client(dispatcherToken).PutAsJsonAsync("/api/settings/offers", new { timeoutSeconds = 60 })).StatusCode);
        }
        finally
        {
            await admin.PutAsJsonAsync("/api/settings/offers", new { timeoutSeconds = RideOfferService.DefaultTimeoutSeconds }).Ok();
        }
    }
}
