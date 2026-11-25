using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Shadow tables (drivers_audit, vehicles_audit, rides_audit, documents) and GET /api/audit/{entity}/{id}; companies / tariffs / users in LoginSessionTests.</summary>
[Collection(ApiCollection.Name)]
public class AuditTests(ApiFactory api)
{
    private static List<JsonElement> Changes(JsonElement entry) => entry.GetProperty("changes").EnumerateArray().ToList();

    private static JsonElement Change(JsonElement entry, string field) =>
        Changes(entry).Single(c => c.GetProperty("field").GetString() == field);

    [Fact]
    public async Task Driver_changes_are_kept_with_who_and_when()
    {
        var (supId, supToken) = await api.NewUserAsync(roleId: 2);
        var sup = api.Client(supToken);
        var phone = Data.Phone();
        var driver = await sup.PostJsonAsync<IdDto>("/api/drivers", new { name = "Audit", surname = $"Driver{Data.Next()}", phone });
        var newPhone = Data.Phone();
        object Body(string p, string? password = null) => new { name = "Audit", surname = "Changed", phone = p, password, blocked = false };
        await sup.PutAsJsonAsync($"/api/drivers/{driver.Id}", Body(newPhone, "new-pin-123")).Ok();
        await sup.PutAsJsonAsync($"/api/drivers/{driver.Id}", Body(newPhone)).Ok(); // nothing new → no line

        // a document added and removed: in the driver's history too
        var doc = await sup.PostJsonAsync<IdDto>($"/api/drivers/{driver.Id}/documents",
            new { documentType = "TaxiPermit", documentNumber = $"AUD-{Data.Next()}", validUntil = "2030-01-01" });
        await sup.DeleteAsync($"/api/drivers/{driver.Id}/documents/{doc.Id}").Ok();

        var history = await sup.GetJsonAsync<List<JsonElement>>($"/api/audit/drivers/{driver.Id}");
        var ops = history.Select(e => $"{e.GetProperty("kind").GetString()}:{e.GetProperty("operation").GetString()}").ToList();
        Assert.Equal(["driver_document:delete", "driver_document:insert", "driver:update", "driver:insert"], ops); // newest first

        var update = history.Single(e => e.GetProperty("kind").GetString() == "driver" && e.GetProperty("operation").GetString() == "update");
        Assert.Equal(supId, update.GetProperty("changedById").GetInt32());
        Assert.False(string.IsNullOrEmpty(update.GetProperty("changedBy").GetString()));
        Assert.Equal("Changed", Change(update, "surname").GetProperty("new").GetString());
        Assert.EndsWith(phone[1..], Change(update, "phone").GetProperty("old").GetString());
        Assert.EndsWith(newPhone[1..], Change(update, "phone").GetProperty("new").GetString());
        // the PIN hash is never copied, only that it changed
        var pin = Change(update, "password_hash");
        Assert.True(pin.GetProperty("hidden").GetBoolean());
        Assert.Equal(JsonValueKind.Null, pin.GetProperty("new").ValueKind);
        Assert.DoesNotContain(Changes(update), c => c.GetProperty("field").GetString() == "updated_at");

        var deleted = history.First();
        Assert.StartsWith("AUD-", deleted.GetProperty("summary").GetProperty("document_number").GetString());
    }

    [Fact]
    public async Task Ride_status_flow_and_vehicle_changes_are_listed()
    {
        var admin = api.Client(api.AdminToken);
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        var (_, staffToken) = await api.NewUserAsync();
        var staff = api.Client(staffToken);
        var ride = await Data.RideAsync(staff, destination: "Letališče Brnik");
        await staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = driver.Id, vehicleId = vehicle.Id }).Ok();
        await staff.PostAsJsonAsync($"/api/rides/{ride.Id}/cancel", new { reason = "audit test" }).Ok();

        var history = await admin.GetJsonAsync<List<JsonElement>>($"/api/audit/rides/{ride.Id}");
        Assert.Equal(["update", "update", "insert"], history.Select(e => e.GetProperty("operation").GetString()).ToList());
        Assert.Equal("assigning", Change(history[1], "status").GetProperty("new").GetString());
        Assert.Equal("ordered", Change(history[1], "status").GetProperty("old").GetString());
        Assert.Equal(driver.Id, Change(history[1], "driver_id").GetProperty("new").GetInt32());
        Assert.Equal("cancelled", Change(history[0], "status").GetProperty("new").GetString());
        Assert.Equal("audit test", Change(history[0], "cancel_reason").GetProperty("new").GetString());

        // deactivating the vehicle
        await admin.PostAsync($"/api/vehicles/{vehicle.Id}/deactivate", null).Ok();
        var vh = await admin.GetJsonAsync<List<JsonElement>>($"/api/audit/vehicles/{vehicle.Id}");
        Assert.False(Change(vh[0], "active").GetProperty("new").GetBoolean());
    }

    [Fact]
    public async Task Only_supervisors_see_the_history()
    {
        var (_, dispatcher) = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client(dispatcher).GetAsync("/api/audit/drivers/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client(api.AdminToken).GetAsync("/api/audit/clients/1")).StatusCode);
    }
}
