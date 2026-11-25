using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Units;
using System.Net.Http.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Database rules of driver_shifts / unit_states (no API yet: the driver app's car login comes later).</summary>
[Collection(ApiCollection.Name)]
public class ShiftTests(ApiFactory api)
{
    private async Task<(int Driver, int Driver2, int Vehicle, int Vehicle2)> DataAsync()
    {
        var admin = api.Client(api.AdminToken);
        return ((await Data.DriverAsync(admin)).Id, (await Data.DriverAsync(admin)).Id,
            (await Data.VehicleAsync(admin)).Id, (await Data.VehicleAsync(admin)).Id);
    }

    private TaxiDbContext Db() => api.Services.CreateScope().ServiceProvider.GetRequiredService<TaxiDbContext>();

    [Fact]
    public async Task A_driver_and_a_vehicle_have_one_running_shift_each()
    {
        var (driver, driver2, vehicle, vehicle2) = await DataAsync();
        var now = DateTime.UtcNow;
        await using (var db = Db())
        {
            db.DriverShifts.Add(new DriverShift { DriverId = driver, VehicleId = vehicle, DeviceId = "phone-1", StartedAt = now });
            await db.SaveChangesAsync();
        }

        // same driver in another car, or another driver in the same car, while the shift runs
        await using (var db = Db())
        {
            db.DriverShifts.Add(new DriverShift { DriverId = driver, VehicleId = vehicle2, StartedAt = now });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        await using (var db = Db())
        {
            db.DriverShifts.Add(new DriverShift { DriverId = driver2, VehicleId = vehicle, StartedAt = now });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // after the shift ends both are free again
        await using (var db = Db())
        {
            var shift = await db.DriverShifts.SingleAsync(s => s.DriverId == driver && s.EndedAt == null);
            shift.EndedAt = now.AddHours(8);
            shift.EndReason = ShiftEndReason.Logout;
            db.DriverShifts.Add(new DriverShift { DriverId = driver2, VehicleId = vehicle, StartedAt = now.AddHours(8) });
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.DriverShifts.CountAsync(s => s.VehicleId == vehicle));
        }
    }

    [Fact]
    public async Task A_shift_ends_with_a_reason()
    {
        var (driver, _, vehicle, _) = await DataAsync();
        await using var db = Db();
        db.DriverShifts.Add(new DriverShift { DriverId = driver, VehicleId = vehicle, StartedAt = DateTime.UtcNow, EndedAt = DateTime.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Unit_state_is_one_row_per_car_with_the_logged_in_driver()
    {
        var (driver, _, vehicle, vehicle2) = await DataAsync();
        await using (var db = Db())
        {
            var shift = new DriverShift { DriverId = driver, VehicleId = vehicle, StartedAt = DateTime.UtcNow };
            db.DriverShifts.Add(shift);
            db.UnitStates.Add(new UnitState
            {
                VehicleId = vehicle, Shift = shift, DriverId = driver, Lat = 46.0514m, Lng = 14.5060m, Heading = 90, Status = 0,
                PositionAt = DateTime.UtcNow, Position = true, Taximeter = 2, LastTask = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        await using (var db = Db())
        {
            var state = await db.UnitStates.Include(s => s.Shift).SingleAsync(s => s.VehicleId == vehicle);
            Assert.Equal(driver, state.Shift!.DriverId);
            Assert.NotEqual(default, state.UpdatedAt); // filled by the database
            Assert.True(state.Position);
            Assert.Equal((short)2, state.Taximeter);
            Assert.NotNull(state.LastTask);

            // the same driver can't be in a second car
            db.UnitStates.Add(new UnitState { VehicleId = vehicle2, DriverId = driver, Status = 0 });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        await using (var db = Db())
        {
            // half a position is refused
            db.UnitStates.Add(new UnitState { VehicleId = vehicle2, Lat = 46m, Status = -1 });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }

    private (ShiftService Shifts, TaxiDbContext Db) Service()
    {
        var sp = api.Services.CreateScope().ServiceProvider;
        return (sp.GetRequiredService<ShiftService>(), sp.GetRequiredService<TaxiDbContext>());
    }

    [Fact]
    public async Task A_new_login_takes_the_car_over()
    {
        var (a, b, car, car2) = await DataAsync();
        var (shifts, db) = Service();
        var first = await shifts.StartAsync(a, car, "phone-a");
        Assert.Same(first, await shifts.StartAsync(a, car, "phone-a2")); // same driver, same car: shift goes on

        var second = await shifts.StartAsync(b, car, "phone-b");
        var (_, check) = Service();
        var old = await check.DriverShifts.SingleAsync(x => x.Id == first.Id);
        Assert.Equal(ShiftEndReason.Takeover, old.EndReason);
        Assert.NotNull(old.RidesCompleted); // totals filled at the end
        Assert.Equal(b, (await check.UnitStates.SingleAsync(u => u.VehicleId == car)).DriverId);

        // driver b moves to another car: the first car is left without a driver
        await shifts.StartAsync(b, car2, "phone-b");
        var (_, check2) = Service();
        Assert.Equal(ShiftEndReason.Takeover, (await check2.DriverShifts.SingleAsync(x => x.Id == second.Id)).EndReason);
        var firstCar = await check2.UnitStates.SingleAsync(u => u.VehicleId == car);
        Assert.Null(firstCar.DriverId);
        Assert.Null(firstCar.ShiftId);
        Assert.Equal(b, (await check2.UnitStates.SingleAsync(u => u.VehicleId == car2)).DriverId);
    }

    [Fact]
    public async Task Ending_a_shift_counts_the_rides_and_money()
    {
        var staff = api.Client(api.AdminToken);
        var car = (await Data.VehicleAsync(staff)).Id;
        var driver = (await Data.DriverAsync(staff, car)).Id;
        var (shifts, _) = Service();
        var shift = await shifts.StartAsync(driver, car, "phone", DateTime.UtcNow.AddMinutes(-1));

        // offered + accepted + completed, cash 20
        var cashRide = await Data.RideAsync(staff, paymentTypeId: 1);
        await staff.PostAsJsonAsync($"/api/rides/{cashRide.Id}/assign", new { driverId = driver, vehicleId = car }).Ok();
        await staff.PostAsync($"/api/rides/{cashRide.Id}/confirm", null).Ok();
        await staff.PostAsync($"/api/rides/{cashRide.Id}/pickup", null).Ok();
        await staff.PostAsJsonAsync($"/api/rides/{cashRide.Id}/complete", new { finalPrice = 20m }).Ok();
        // offered + completed without confirming, card 15
        var cardRide = await Data.RideAsync(staff, paymentTypeId: 2);
        await Data.CompleteAsync(staff, cardRide.Id, driver, car, 15m);
        // offered, then given to nobody
        var dropped = await Data.RideAsync(staff);
        await staff.PostAsJsonAsync($"/api/rides/{dropped.Id}/assign", new { driverId = driver, vehicleId = car }).Ok();
        await staff.PostAsJsonAsync($"/api/rides/{dropped.Id}/assign", new { driverId = (int?)null }).Ok();

        var ended = await shifts.EndAsync(shift.Id, ShiftEndReason.Logout, DateTime.UtcNow.AddMinutes(1));
        Assert.NotNull(ended);
        Assert.Equal(3, ended.RidesOffered);
        Assert.Equal(1, ended.RidesAccepted);
        Assert.Equal(2, ended.RidesCompleted);
        Assert.Equal(0, ended.StreetPickups);
        Assert.Equal(35m, ended.Earned);
        Assert.Equal(20m, ended.Cash);
        Assert.Equal(15m, ended.Card);
        Assert.Equal(0m, ended.Invoice);
        Assert.Equal(0, ended.PauseSeconds);
    }

    [Fact]
    public async Task A_silent_shift_ends_when_the_app_was_last_seen()
    {
        var (driver, _, car, _) = await DataAsync();
        var (shifts, _) = Service();
        var start = DateTime.UtcNow.AddHours(-2);
        var shift = await shifts.StartAsync(driver, car, "phone", start);

        Assert.True(await shifts.EndSilentAsync() >= 1);
        var (_, check) = Service();
        var ended = await check.DriverShifts.SingleAsync(x => x.Id == shift.Id);
        Assert.Equal(ShiftEndReason.Timeout, ended.EndReason);
        Assert.Equal(start, ended.EndedAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Null((await check.UnitStates.SingleAsync(u => u.VehicleId == car)).DriverId);

        // a shift whose app reported recently goes on
        var fresh = await shifts.StartAsync(driver, car, "phone");
        await shifts.EndSilentAsync();
        var (_, check2) = Service();
        Assert.Null((await check2.DriverShifts.SingleAsync(x => x.Id == fresh.Id)).EndedAt);
    }

    [Fact]
    public async Task Pause_and_resume_add_up_the_pause_time()
    {
        var phone = Data.Phone();
        var admin = api.Client(api.AdminToken);
        var car = (await Data.VehicleAsync(admin)).Id;
        var driver = (await admin.PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "Pause", surname = $"Driver{Data.Next()}", phone, password = "driver-pin-1", defaultVehicleId = car,
        })).Id;
        var login = await api.Client().PostAsJsonAsync("/api/driver/login", new { phone, password = "driver-pin-1" });
        var token = (await login.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("token").GetString();
        var app = api.Client(token);

        // no car login yet
        Assert.Equal(System.Net.HttpStatusCode.NoContent, (await app.GetAsync("/api/driver/shift")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await app.PostAsync("/api/driver/pause", null)).StatusCode);

        var (shifts, _) = Service();
        var shift = await shifts.StartAsync(driver, car, "phone", DateTime.UtcNow.AddHours(-1));

        var paused = await app.PostJsonAsync<System.Text.Json.JsonElement>("/api/driver/pause", null);
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, paused.GetProperty("pauseStartedAt").ValueKind);
        var again = await app.PostJsonAsync<System.Text.Json.JsonElement>("/api/driver/pause", null); // second press: same pause
        Assert.Equal(paused.GetProperty("pauseStartedAt").GetDateTime(), again.GetProperty("pauseStartedAt").GetDateTime(),
            TimeSpan.FromMilliseconds(1)); // the database keeps microseconds

        // a 10-minute pause, done through the service so the time is known
        var (s2, _) = Service();
        var start = DateTime.UtcNow.AddMinutes(-30);
        await s2.ResumeAsync(driver);
        await s2.PauseAsync(driver, start);
        await s2.ResumeAsync(driver, start.AddMinutes(10));
        var (_, check) = Service();
        var row = await check.DriverShifts.SingleAsync(x => x.Id == shift.Id);
        Assert.InRange(row.PauseSeconds, 600, 605); // + the few ms of the first pause
        Assert.Null(row.PauseStartedAt);

        // a pause still running when the shift ends counts until the end
        var (s3, _) = Service();
        await s3.PauseAsync(driver, DateTime.UtcNow.AddMinutes(-5));
        var ended = await s3.EndAsync(shift.Id, ShiftEndReason.Logout);
        Assert.Null(ended!.PauseStartedAt);
        Assert.InRange(ended.PauseSeconds, 895, 910);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await app.PostAsync("/api/driver/resume", null)).StatusCode);
    }

    [Fact]
    public async Task The_driver_app_logs_in_to_a_car_reports_and_logs_out()
    {
        var admin = api.Client(api.AdminToken);
        var car = await Data.VehicleAsync(admin);
        var carInfo = await admin.GetJsonAsync<System.Text.Json.JsonElement>($"/api/vehicles/{car.Id}");
        var number = carInfo.GetProperty("vehicleNumber").GetString()!;
        var registration = carInfo.GetProperty("registration").GetString()!;

        async Task<(int Id, HttpClient App)> DriverAppAsync()
        {
            var phone = Data.Phone();
            var id = (await admin.PostJsonAsync<IdDto>("/api/drivers", new
            {
                name = "App", surname = $"Driver{Data.Next()}", phone, password = "driver-pin-1",
            })).Id;
            var login = await api.Client().PostAsJsonAsync("/api/driver/login", new { phone, password = "driver-pin-1" });
            var token = (await login.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("token").GetString();
            return (id, api.Client(token));
        }
        var (aId, a) = await DriverAppAsync();
        var (_, b) = await DriverAppAsync();

        Assert.Equal(System.Net.HttpStatusCode.BadRequest,
            (await a.PostAsJsonAsync("/api/driver/shift/start", new { vehicle = "NO-SUCH-CAR" })).StatusCode);
        var started = await a.PostJsonAsync<System.Text.Json.JsonElement>("/api/driver/shift/start", new { vehicle = number, deviceId = "phone-a" });
        Assert.Equal(car.Id, started.GetProperty("vehicleId").GetInt32());

        // reports keep the shift alive and fill the car's state
        await a.PostAsJsonAsync("/api/driver/heartbeat", new { lat = 46.0514m, lng = 14.506m, heading = 90, taximeter = 1 }).Ok();
        var (_, db) = Service();
        var state = await db.UnitStates.SingleAsync(u => u.VehicleId == car.Id);
        Assert.Equal(aId, state.DriverId);
        Assert.True(state.Position);
        Assert.Equal(46.0514m, state.Lat);
        Assert.Equal((short)1, state.Taximeter);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest,
            (await a.PostAsJsonAsync("/api/driver/heartbeat", new { lat = 46.0m })).StatusCode);

        // driver b logs in to the same car by its registration: a's shift ends (takeover), a can't report any more
        await b.PostJsonAsync<System.Text.Json.JsonElement>("/api/driver/shift/start", new { vehicle = registration.ToLowerInvariant(), deviceId = "phone-b" });
        Assert.Equal(System.Net.HttpStatusCode.NoContent, (await a.GetAsync("/api/driver/shift")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await a.PostAsJsonAsync("/api/driver/heartbeat", new { })).StatusCode);

        var ended = await b.PostJsonAsync<System.Text.Json.JsonElement>("/api/driver/shift/end", null);
        Assert.Equal("Logout", ended.GetProperty("endReason").GetString());
        Assert.Equal(0, ended.GetProperty("ridesCompleted").GetInt32());
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await b.PostAsync("/api/driver/shift/end", null)).StatusCode);
        var (_, db2) = Service();
        Assert.Null((await db2.UnitStates.SingleAsync(u => u.VehicleId == car.Id)).DriverId);
        Assert.Equal(ShiftEndReason.Takeover,
            (await db2.DriverShifts.Where(x => x.DriverId == aId).OrderBy(x => x.Id).LastAsync()).EndReason);
    }

    [Fact]
    public async Task A_dispatcher_ends_a_shift_from_the_car_popup()
    {
        var admin = api.Client(api.AdminToken);
        var car = await Data.VehicleAsync(admin);
        var number = (await admin.GetJsonAsync<System.Text.Json.JsonElement>($"/api/vehicles/{car.Id}")).GetProperty("vehicleNumber").GetString()!;
        var driver = (await Data.DriverAsync(admin)).Id;
        var (shifts, _) = Service();
        var shift = await shifts.StartAsync(driver, car.Id, "phone");

        var tracker = api.Services.GetRequiredService<UnitTracker>();
        try
        {
            // the car list shows who is logged in
            tracker.Update([new UnitMarker(77, number, 46.05, 14.5, 0, 0, 0, null)]);
            var (_, dispatcherToken) = await api.NewUserAsync();
            var staff = api.Client(dispatcherToken);
            var units = await staff.GetJsonAsync<System.Text.Json.JsonElement>("/api/units");
            var unit = units.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("title").GetString() == number);
            Assert.Equal(shift.Id, unit.GetProperty("shift").GetProperty("id").GetInt64());

            await staff.PostAsync($"/api/shifts/{shift.Id}/end", null).Ok();
            var (_, db) = Service();
            var ended = await db.DriverShifts.SingleAsync(x => x.Id == shift.Id);
            Assert.Equal(ShiftEndReason.Admin, ended.EndReason);
            Assert.NotNull(ended.RidesCompleted);
            Assert.Equal(System.Net.HttpStatusCode.Conflict, (await staff.PostAsync($"/api/shifts/{shift.Id}/end", null)).StatusCode);
            Assert.Equal(System.Net.HttpStatusCode.NotFound, (await staff.PostAsync("/api/shifts/999999999/end", null)).StatusCode);

            units = await staff.GetJsonAsync<System.Text.Json.JsonElement>("/api/units");
            unit = units.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("title").GetString() == number);
            Assert.Equal(System.Text.Json.JsonValueKind.Null, unit.GetProperty("shift").ValueKind);
        }
        finally
        {
            tracker.Update([]);
        }
    }

    [Fact]
    public async Task The_map_shows_the_logged_in_driver_instead_of_the_default_one()
    {
        var admin = api.Client(api.AdminToken);
        var car = await Data.VehicleAsync(admin);
        var number = (await admin.GetJsonAsync<System.Text.Json.JsonElement>($"/api/vehicles/{car.Id}")).GetProperty("vehicleNumber").GetString()!;
        var usual = (await Data.DriverAsync(admin, car.Id)).Id;   // the car is his default vehicle
        var other = (await Data.DriverAsync(admin)).Id;

        var tracker = api.Services.GetRequiredService<UnitTracker>();
        try
        {
            tracker.Update([new UnitMarker(78, number, 46.05, 14.5, 0, 0, 0, null)]);
            async Task<List<int>> Drivers()
            {
                var units = await admin.GetJsonAsync<System.Text.Json.JsonElement>("/api/units");
                return units.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("title").GetString() == number)
                    .GetProperty("drivers").EnumerateArray().Select(d => d.GetProperty("id").GetInt32()).ToList();
            }
            Assert.Equal([usual], await Drivers()); // nobody logged in: the default driver (a guess)

            var (shifts, _) = Service();
            var shift = await shifts.StartAsync(other, car.Id, "phone");
            Assert.Equal([other], await Drivers()); // logged in: the real driver

            var recipients = await admin.GetJsonAsync<System.Text.Json.JsonElement>("/api/messages/broadcasts/recipients");
            Assert.True(recipients.GetProperty("working").GetInt32() >= 1);

            await shifts.EndAsync(shift.Id, ShiftEndReason.Logout);
            Assert.Equal([usual], await Drivers());
        }
        finally
        {
            tracker.Update([]);
        }
    }
}
