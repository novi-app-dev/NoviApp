using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Tests;

/// <summary>The driver app moves its rides on: offer → accept → arrived → start → finish, no-show, street ride, earnings, app positions.</summary>
[Collection(ApiCollection.Name)]
public class DriverRideTests(ApiFactory api)
{
    private const string Password = "driver-pin-2";

    private HttpClient Staff => api.Client(api.AdminToken);

    private record AppDriver(int DriverId, int VehicleId, string Number, HttpClient App);

    private async Task<AppDriver> DriverAsync(bool monthly = false)
    {
        var number = $"A{Data.Next()}";
        var car = await Staff.PostJsonAsync<IdDto>("/api/vehicles", new
        {
            registration = $"LJ A{Data.Next()}", vehicleNumber = number, make = "Toyota", model = "Corolla", seats = 4,
        });
        var phone = Data.Phone();
        var d = await Staff.PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "App", surname = $"Driver{Data.Next()}", driverNumber = $"A{Data.Next()}", phone, password = Password,
            defaultVehicleId = car.Id, monthlyPayment = monthly, monthlyFee = monthly ? 300m : (decimal?)null,
        });
        var login = await api.Client().PostAsJsonAsync("/api/driver/login", new { phone, password = Password });
        login.EnsureSuccessStatusCode();
        var app = api.Client((await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!);
        await app.PostAsJsonAsync("/api/driver/shift/start", new { vehicle = number, deviceId = "phone" }).Ok();
        return new(d.Id, car.Id, number, app);
    }

    /// <summary>A ride offered to this driver's car and accepted in the app.</summary>
    private async Task<long> AcceptedRideAsync(AppDriver d, int? companyId = null)
    {
        var ride = await Data.RideAsync(Staff, companyId: companyId, destination: "Letališče Jožeta Pučnika");
        await Staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = d.DriverId, vehicleId = d.VehicleId }).Ok();
        var offer = (await d.App.GetJsonAsync<JsonElement>("/api/driver/offers")).EnumerateArray()
            .Single(o => o.GetProperty("rideId").GetInt64() == ride.Id);
        await d.App.PostAsync($"/api/driver/offers/{offer.GetProperty("id").GetInt64()}/accept", null).Ok();
        return ride.Id;
    }

    private static async Task<JsonElement> Post(HttpClient c, string url, object? body = null)
    {
        var res = body is null ? await c.PostAsync(url, null) : await c.PostAsJsonAsync(url, body);
        Assert.True(res.IsSuccessStatusCode, $"{url}: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return await res.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    [Fact]
    public async Task Driver_runs_the_whole_ride_in_the_app()
    {
        var d = await DriverAsync();
        var email = $"drv{Data.Next()}@example.com";
        await Staff.PutAsJsonAsync("/api/settings/ride-email", new { enabled = true }).Ok();
        var company = await Staff.PostJsonAsync<IdDto>("/api/companies", new
        {
            name = $"Hotel {Data.Next()}", companyType = "External", delayedPayment = true, discountPercent = 0, email,
        });
        var rideId = await AcceptedRideAsync(d, company.Id);

        var current = Assert.Single((await d.App.GetJsonAsync<JsonElement>("/api/driver/rides/current")).EnumerateArray());
        Assert.Equal(rideId, current.GetProperty("id").GetInt64());
        Assert.Equal("Assigned", current.GetProperty("status").GetString());
        Assert.True(current.GetProperty("companyInvoice").GetBoolean());   // delayed payment: no money from the passenger
        Assert.Equal(d.Number, current.GetProperty("vehicle").GetString());

        // start before arriving is fine (the passenger may wait at the curb), but finish before start is not
        Assert.Equal(HttpStatusCode.Conflict, (await d.App.PostAsJsonAsync($"/api/driver/rides/{rideId}/finish", new { finalPrice = 10 })).StatusCode);

        var arrived = await Post(d.App, $"/api/driver/rides/{rideId}/arrived");
        var at = arrived.GetProperty("arrivedAt").GetDateTime();
        Assert.Equal(at, (await Post(d.App, $"/api/driver/rides/{rideId}/arrived")).GetProperty("arrivedAt").GetDateTime()); // first tap kept
        Assert.Equal(at, (await Staff.GetJsonAsync<JsonElement>($"/api/rides/{rideId}")).GetProperty("arrivedAt").GetDateTime());

        // no-show only after 5 minutes of waiting
        var early = await d.App.PostAsync($"/api/driver/rides/{rideId}/no-show", null);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("5 min", await early.Content.ReadAsStringAsync());

        Assert.Equal("PickedUp", (await Post(d.App, $"/api/driver/rides/{rideId}/start")).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await d.App.PostAsJsonAsync($"/api/driver/rides/{rideId}/finish", new { })).StatusCode);
        var done = await Post(d.App, $"/api/driver/rides/{rideId}/finish", new { finalPrice = 24.5m });
        Assert.Equal("Completed", done.GetProperty("status").GetString());
        Assert.Equal(24.5m, done.GetProperty("finalPrice").GetDecimal());

        var ride = await Staff.GetJsonAsync<JsonElement>($"/api/rides/{rideId}");
        Assert.Equal(24.5m, ride.GetProperty("finalPrice").GetDecimal());
        Assert.NotEqual(JsonValueKind.Null, ride.GetProperty("vatAmount").ValueKind);        // payment breakdown frozen
        Assert.NotEqual(JsonValueKind.Null, ride.GetProperty("commissionAmount").ValueKind);
        var mails = await Staff.GetJsonAsync<JsonElement>($"/api/rides/{rideId}/emails");
        Assert.Contains(mails.EnumerateArray(), m => m.GetProperty("toAddress").GetString() == email);   // ride email queued
        Assert.Empty((await d.App.GetJsonAsync<JsonElement>("/api/driver/rides/current")).EnumerateArray());

        var earnings = await d.App.GetJsonAsync<JsonElement>("/api/driver/earnings");
        Assert.Equal(1, earnings.GetProperty("rides").GetInt32());
        Assert.Equal(24.5m, earnings.GetProperty("earned").GetDecimal());
        Assert.Equal(ride.GetProperty("commissionAmount").GetDecimal(), earnings.GetProperty("commission").GetDecimal());
        var day = Assert.Single(earnings.GetProperty("days").EnumerateArray());
        Assert.Equal(24.5m, day.GetProperty("earned").GetDecimal());
        var history = Assert.Single((await d.App.GetJsonAsync<JsonElement>("/api/driver/rides")).EnumerateArray());
        Assert.Equal(rideId, history.GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Rides_of_other_drivers_are_not_found_and_no_show_after_waiting_works()
    {
        var d = await DriverAsync();
        var other = await DriverAsync();
        var rideId = await AcceptedRideAsync(d);
        Assert.Equal(HttpStatusCode.NotFound, (await other.App.PostAsync($"/api/driver/rides/{rideId}/arrived", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.App.GetAsync($"/api/driver/rides/{rideId}")).StatusCode);

        // no-show before arriving: not allowed
        Assert.Equal(HttpStatusCode.Conflict, (await d.App.PostAsync($"/api/driver/rides/{rideId}/no-show", null)).StatusCode);
        await Post(d.App, $"/api/driver/rides/{rideId}/arrived");
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().Rides.Where(r => r.Id == rideId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ArrivedAt, DateTime.UtcNow.AddMinutes(-6)));
        Assert.Equal("NoShow", (await Post(d.App, $"/api/driver/rides/{rideId}/no-show")).GetProperty("status").GetString());

        // the board can still unassign: the arrived time goes with the car
        var second = await AcceptedRideAsync(d);
        await Post(d.App, $"/api/driver/rides/{second}/arrived");
        await Staff.PostAsJsonAsync($"/api/rides/{second}/assign", new { driverId = (int?)null }).Ok();
        var back = await Staff.GetJsonAsync<JsonElement>($"/api/rides/{second}");
        Assert.Equal("Ordered", back.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, back.GetProperty("arrivedAt").ValueKind);
    }

    [Fact]
    public async Task Street_ride_starts_picked_up_at_the_car_position()
    {
        var d = await DriverAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await d.App.PostAsJsonAsync("/api/driver/rides/street", new { })).StatusCode);
        await d.App.PostAsJsonAsync("/api/driver/heartbeat", new { lat = 46.0569m, lng = 14.5058m, heading = 90 }).Ok();

        var street = await Post(d.App, "/api/driver/rides/street", new { });
        Assert.Equal("Street", street.GetProperty("source").GetString());
        Assert.Equal("PickedUp", street.GetProperty("status").GetString());
        Assert.Equal("46.05690, 14.50580", street.GetProperty("pickupAddress").GetString());   // no Nominatim in tests
        Assert.Equal("CASH", street.GetProperty("paymentCode").GetString());

        // one passenger at a time
        Assert.Equal(HttpStatusCode.Conflict, (await d.App.PostAsJsonAsync("/api/driver/rides/street", new { })).StatusCode);
        await Post(d.App, $"/api/driver/rides/{street.GetProperty("id").GetInt64()}/finish", new { finalPrice = 8m });
        var earnings = await d.App.GetJsonAsync<JsonElement>("/api/driver/earnings");
        Assert.Equal(8m, earnings.GetProperty("cash").GetDecimal());
    }

    [Fact]
    public async Task Driver_sets_the_destination_with_the_passenger_in_the_car()
    {
        var d = await DriverAsync();
        var rideId = await AcceptedRideAsync(d);
        var target = new { address = "Valvazorjev trg 1, Litija", lat = 46.0577m, lng = 14.8226m };
        // not before the passenger is in the car
        Assert.Equal(HttpStatusCode.Conflict, (await d.App.PostAsJsonAsync($"/api/driver/rides/{rideId}/destination", target)).StatusCode);
        await Post(d.App, $"/api/driver/rides/{rideId}/arrived");
        await Post(d.App, $"/api/driver/rides/{rideId}/start");
        var ride = await Post(d.App, $"/api/driver/rides/{rideId}/destination", target);
        Assert.Equal("Valvazorjev trg 1, Litija", ride.GetProperty("destinationAddress").GetString());
        Assert.Equal(46.0577m, ride.GetProperty("destinationLat").GetDecimal());
        var staff = await Staff.GetJsonAsync<JsonElement>($"/api/rides/{rideId}");
        Assert.Equal("Valvazorjev trg 1, Litija", staff.GetProperty("destinationAddress").GetString());

        // someone else's ride / bad body
        var other = await DriverAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.App.PostAsJsonAsync($"/api/driver/rides/{rideId}/destination", target)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await d.App.PostAsJsonAsync($"/api/driver/rides/{rideId}/destination", new { address = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await d.App.GetAsync("/api/driver/places?q=a")).StatusCode);
    }

    [Fact]
    public async Task Driver_confirms_how_the_passenger_paid_at_the_end()
    {
        var d = await DriverAsync();
        var types = (await d.App.GetJsonAsync<JsonElement>("/api/driver/payment-types")).EnumerateArray()
            .ToDictionary(p => p.GetProperty("code").GetString()!, p => p.GetProperty("id").GetInt32());
        Assert.Contains("CASH", types.Keys);
        Assert.Contains("CARD", types.Keys);
        Assert.DoesNotContain("INV", types.Keys);                  // office only (payment_types.user = false)

        // street ride (cash) paid by card
        await d.App.PostAsJsonAsync("/api/driver/heartbeat", new { lat = 46.0569m, lng = 14.5058m }).Ok();
        var street = await Post(d.App, "/api/driver/rides/street", new { });
        var id = street.GetProperty("id").GetInt64();
        var inv = await Staff.GetJsonAsync<JsonElement>("/api/paymenttypes");
        var invId = inv.EnumerateArray().First(p => p.GetProperty("code").GetString() == "INV").GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Conflict,
            (await d.App.PostAsJsonAsync($"/api/driver/rides/{id}/finish", new { finalPrice = 12m, paymentTypeId = invId })).StatusCode);
        var done = await Post(d.App, $"/api/driver/rides/{id}/finish", new { finalPrice = 12m, paymentTypeId = types["CARD"] });
        Assert.Equal("CARD", done.GetProperty("paymentCode").GetString());
        var earnings = await d.App.GetJsonAsync<JsonElement>("/api/driver/earnings");
        Assert.Equal(12m, earnings.GetProperty("card").GetDecimal());

        // a company that pays later by invoice: the payment can't be changed in the app
        var company = await Data.CompanyAsync(Staff, delayedPayment: true);
        var rideId = await AcceptedRideAsync(d, company.Id);
        await Post(d.App, $"/api/driver/rides/{rideId}/arrived");
        await Post(d.App, $"/api/driver/rides/{rideId}/start");
        var res = await d.App.PostAsJsonAsync($"/api/driver/rides/{rideId}/finish", new { finalPrice = 30m, paymentTypeId = types["CASH"] });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("The company pays this ride by invoice", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        await Post(d.App, $"/api/driver/rides/{rideId}/finish", new { finalPrice = 30m });   // as ordered = fine
    }

    [Fact]
    public async Task Route_checks_the_points_and_is_for_drivers_only()
    {
        var d = await DriverAsync();
        foreach (var bad in new[] { "46.05,14.5", "46.05,14.5;x,y", "95,14.5;46,14", "1,1;1,1;1,1;1,1;1,1;1,1;1,1" })
        {
            var res = await d.App.GetAsync($"/api/driver/route?points={Uri.EscapeDataString(bad)}");
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }
        // maps are off in the tests: a good request answers "routing unavailable"
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await d.App.GetAsync("/api/driver/route?points=46.0569,14.5058;46.06,14.51")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Staff.GetAsync("/api/driver/route?points=46.0569,14.5058;46.06,14.51")).StatusCode);
    }

    [Fact]
    public async Task Stands_list_every_stand_with_its_queue_for_drivers_only()
    {
        var d = await DriverAsync();
        var stands = await d.App.GetJsonAsync<JsonElement>("/api/driver/stands");
        Assert.True(stands.GetArrayLength() >= 3);    // the test data set's stands, also with nobody waiting
        foreach (var s in stands.EnumerateArray())
        {
            Assert.False(string.IsNullOrEmpty(s.GetProperty("title").GetString()));
            Assert.Equal(JsonValueKind.Array, s.GetProperty("cars").ValueKind);
            Assert.InRange(s.GetProperty("center").GetProperty("lat").GetDouble(), 45.0, 47.0);   // for "nearest first"
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Staff.GetAsync("/api/driver/stands")).StatusCode);

        var zones = await d.App.GetJsonAsync<JsonElement>("/api/driver/zones");
        Assert.True(zones.GetArrayLength() >= 3);     // the test data set's zones
        Assert.All(zones.EnumerateArray(), z => Assert.Equal(JsonValueKind.Array, z.GetProperty("cars").ValueKind));
        Assert.Equal(HttpStatusCode.Forbidden, (await Staff.GetAsync("/api/driver/zones")).StatusCode);

        // admin "Driver app": both lists on by default; stands off hides the stands list only
        var settings = await d.App.GetJsonAsync<JsonElement>("/api/driver/settings");
        Assert.True(settings.GetProperty("showStands").GetBoolean());
        Assert.True(settings.GetProperty("showZones").GetBoolean());
        var (_, dispatcher) = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client(dispatcher).PutAsJsonAsync("/api/settings/driver-app",
            new { showStands = false, showZones = true })).StatusCode);
        try
        {
            await Staff.PutAsJsonAsync("/api/settings/driver-app", new { showStands = false, showZones = true }).Ok();
            Assert.False((await d.App.GetJsonAsync<JsonElement>("/api/driver/settings")).GetProperty("showStands").GetBoolean());
            var off = await d.App.GetAsync("/api/driver/stands");
            Assert.Equal(HttpStatusCode.Forbidden, off.StatusCode);
            Assert.Equal("The stands list is turned off", (await off.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
            Assert.Equal(HttpStatusCode.OK, (await d.App.GetAsync("/api/driver/zones")).StatusCode);
            Assert.False((await api.Client(dispatcher).GetJsonAsync<JsonElement>("/api/settings/driver-app")).GetProperty("showStands").GetBoolean());

            // zones: free cars on, busy cars off by default; busy on adds a "busy" list to every zone
            Assert.True(settings.GetProperty("zoneFreeCars").GetBoolean());
            Assert.False(settings.GetProperty("zoneBusyCars").GetBoolean());
            await Staff.PutAsJsonAsync("/api/settings/driver-app",
                new { showStands = true, showZones = true, zoneFreeCars = false, zoneBusyCars = true }).Ok();
            var both = await d.App.GetJsonAsync<JsonElement>("/api/driver/settings");
            Assert.False(both.GetProperty("zoneFreeCars").GetBoolean());
            Assert.True(both.GetProperty("zoneBusyCars").GetBoolean());
            Assert.All((await d.App.GetJsonAsync<JsonElement>("/api/driver/zones")).EnumerateArray(), z =>
            {
                Assert.Equal(0, z.GetProperty("cars").GetArrayLength());
                Assert.Equal(JsonValueKind.Array, z.GetProperty("busy").ValueKind);
            });
        }
        finally
        {
            await Staff.PutAsJsonAsync("/api/settings/driver-app", new { showStands = true, showZones = true });
        }
    }

    [Fact]
    public async Task App_positions_become_cars_on_the_map()
    {
        var d = await DriverAsync();
        await d.App.PostAsJsonAsync("/api/driver/heartbeat", new { lat = 46.05m, lng = 14.50m, heading = 10 }).Ok();
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
        var app = await AppUnits.LoadAsync(db, DateTime.UtcNow);
        var mine = Assert.Single(app, u => u.Title == d.Number);
        Assert.Equal(0, mine.Status);   // free

        // the app wins over a feed unit with the same title
        var merged = AppUnits.Merge([new UnitMarker(7, d.Number, 45.0, 13.0, 0, 0, 0, null)], app);
        Assert.Single(merged, u => u.Title == d.Number && u.Lat == 46.05);

        var tracker = api.Services.GetRequiredService<UnitTracker>();
        try
        {
            tracker.Update(merged);
            var units = await Staff.GetJsonAsync<JsonElement>("/api/units");
            var unit = units.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("title").GetString() == d.Number);
            Assert.True(unit.GetProperty("fromApp").GetBoolean());

            // paused = offline; a ride makes it busy
            await d.App.PostAsync("/api/driver/pause", null).Ok();
            Assert.Equal(-1, (await AppUnits.LoadAsync(db, DateTime.UtcNow)).Single(u => u.Title == d.Number).Status);
            await d.App.PostAsync("/api/driver/resume", null).Ok();
            await AcceptedRideAsync(d);
            Assert.Equal(2, (await AppUnits.LoadAsync(db, DateTime.UtcNow)).Single(u => u.Title == d.Number).Status);

            // an old position is not shown
            Assert.DoesNotContain(await AppUnits.LoadAsync(db, DateTime.UtcNow.AddMinutes(2)), u => u.Title == d.Number);
        }
        finally
        {
            tracker.Fail();
        }
    }
}
