using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>ride_statuses: the old system's 9 statuses with colours; admins rename / recolour them.</summary>
[Collection(ApiCollection.Name)]
public class RideStatusTests(ApiFactory api)
{
    [Fact]
    public async Task Seeded_list_and_admin_edit()
    {
        var (_, dispatcher) = await api.NewUserAsync();
        var list = await api.Client(dispatcher).GetJsonAsync<List<JsonElement>>("/api/ride-statuses");
        Assert.Equal(9, list.Count);
        Assert.Equal("New customer", list[0].GetProperty("name").GetString());
        Assert.Equal("FF4500", list[7].GetProperty("color").GetString());

        // dispatchers can't change them; bad colour = 400
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.Client(dispatcher).PutAsJsonAsync("/api/ride-statuses/8", new { name = "x", color = "000000" })).StatusCode);
        var admin = api.Client(api.AdminToken);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync("/api/ride-statuses/8", new { name = "Deleted", color = "black" })).StatusCode);

        // id 8 is unused by rides, so the edit can't disturb other tests; '#' and lower case are accepted
        await admin.PutAsJsonAsync("/api/ride-statuses/8", new { name = "Deleted ", color = "#1a2b3c" }).Ok();
        var row = await admin.GetJsonAsync<JsonElement>("/api/ride-statuses/8");
        Assert.Equal("Deleted", row.GetProperty("name").GetString());
        Assert.Equal("1A2B3C", row.GetProperty("color").GetString());
        await admin.PutAsJsonAsync("/api/ride-statuses/8", new { name = "Deleted", color = "000000" }).Ok();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/ride-statuses/9")).StatusCode);
    }

    [Fact]
    public async Task Assign_offers_the_car_until_confirmed_and_supervisors_delete_finished_rides()
    {
        var admin = api.Client(api.AdminToken);
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        var (_, staffToken) = await api.NewUserAsync();
        var staff = api.Client(staffToken);
        var ride = await Data.RideAsync(staff);
        string Status() => staff.GetJsonAsync<RideDto>($"/api/rides/{ride.Id}").Result.Status;

        // confirm only after an offer
        Assert.Equal(HttpStatusCode.Conflict, (await staff.PostAsync($"/api/rides/{ride.Id}/confirm", null)).StatusCode);
        await staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = driver.Id }).Ok();
        Assert.Equal("Assigning", Status());
        // still open: on the board, can be taken back
        Assert.Contains(await staff.GetJsonAsync<List<RideDto>>("/api/rides/open"), r => r.Id == ride.Id);
        await staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = (int?)null }).Ok();
        Assert.Equal("Ordered", Status());

        await staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = driver.Id }).Ok();
        await staff.PostAsync($"/api/rides/{ride.Id}/confirm", null).Ok();
        Assert.Equal("Assigned", Status());
        Assert.Equal(HttpStatusCode.Conflict, (await staff.PostAsync($"/api/rides/{ride.Id}/confirm", null)).StatusCode);

        // delete: supervisors only, finished rides only
        var sup = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        Assert.Equal(HttpStatusCode.Conflict, (await sup.PostAsync($"/api/rides/{ride.Id}/delete", null)).StatusCode);
        await staff.PostAsync($"/api/rides/{ride.Id}/pickup", null).Ok();
        await staff.PostAsJsonAsync($"/api/rides/{ride.Id}/complete", new { finalPrice = 12m }).Ok();
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsync($"/api/rides/{ride.Id}/delete", null)).StatusCode);
        await sup.PostAsync($"/api/rides/{ride.Id}/delete", null).Ok();
        Assert.Equal("Deleted", Status());
        var found = await sup.GetJsonAsync<Paged<RideDto>>($"/api/rides?search=%23{ride.Id}");
        Assert.Equal("Deleted", Assert.Single(found.Items).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await sup.PostAsync($"/api/rides/{ride.Id}/delete", null)).StatusCode);

        // pickup straight from an unconfirmed offer is allowed (the pickup confirms it)
        var other = await Data.RideAsync(staff);
        await staff.PostAsJsonAsync($"/api/rides/{other.Id}/assign", new { driverId = driver.Id }).Ok();
        await staff.PostAsync($"/api/rides/{other.Id}/pickup", null).Ok();
    }
}
