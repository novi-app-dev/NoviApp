using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Data;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class DocumentTests(ApiFactory api)
{
    private static string Day(int fromToday) => DateTime.Today.AddDays(fromToday).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Only_the_current_document_of_each_kind_warns()
    {
        var admin = api.Client(api.AdminToken);
        var driver = await Data.DriverAsync(admin);
        var docs = $"/api/drivers/{driver.Id}/documents";
        var old = $"OLD-{Data.Next()}";
        var soon = $"SOON-{Data.Next()}";
        var renewed = $"NEW-{Data.Next()}";
        // licence: expired, then renewed for years → no warning; permit: runs out in 10 days → warning
        await admin.PostAsJsonAsync(docs, new { documentType = "DrivingLicence", documentNumber = old, validUntil = Day(-5) }).Ok();
        await admin.PostAsJsonAsync(docs, new { documentType = "DrivingLicence", documentNumber = renewed, validUntil = Day(3000) }).Ok();
        await admin.PostAsJsonAsync(docs, new { documentType = "TaxiPermit", documentNumber = soon, validUntil = Day(10) }).Ok();

        var (_, dispatcher) = await api.NewUserAsync();
        var list = await api.Client(dispatcher).GetJsonAsync<JsonElement>("/api/documents/expiring?days=30");
        var numbers = list.GetProperty("items").EnumerateArray().Select(d => d.GetProperty("documentNumber").GetString()).ToList();

        Assert.Contains(soon, numbers);
        Assert.DoesNotContain(old, numbers);
        Assert.DoesNotContain(renewed, numbers);
        var item = list.GetProperty("items").EnumerateArray().First(d => d.GetProperty("documentNumber").GetString() == soon);
        Assert.Equal(10, item.GetProperty("daysLeft").GetInt32());
        Assert.Equal("Driver", item.GetProperty("ownerKind").GetString());
    }

    [Fact]
    public async Task Assigning_a_driver_with_an_expired_document_warns_but_assigns()
    {
        var admin = api.Client(api.AdminToken);
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        var number = $"EXP-{Data.Next()}";
        await admin.PostAsJsonAsync($"/api/vehicles/{vehicle.Id}/documents",
            new { documentType = "Insurance", documentNumber = number, validUntil = Day(-1) }).Ok();

        var ride = await Data.RideAsync(admin);
        var res = await admin.PostJsonAsync<JsonElement>($"/api/rides/{ride.Id}/assign", new { driverId = driver.Id });

        Assert.Contains(res.GetProperty("expiredDocuments").EnumerateArray(), d => d.GetProperty("documentNumber").GetString() == number);
        Assert.Equal("Assigning", (await admin.GetJsonAsync<RideDto>($"/api/rides/{ride.Id}")).Status);
    }
    [Fact]
    public async Task A_hidden_warning_comes_back_after_five_days_and_only_for_that_user()
    {
        var admin = api.Client(api.AdminToken);
        var driver = await Data.DriverAsync(admin);
        var number = $"SNZ-{Data.Next()}";
        await admin.PostAsJsonAsync($"/api/drivers/{driver.Id}/documents",
            new { documentType = "TaxiPermit", documentNumber = number, validUntil = Day(-3) }).Ok();
        var (meId, meToken) = await api.NewUserAsync();
        var me = api.Client(meToken);
        var other = api.Client((await api.NewUserAsync()).Token);
        async Task<bool> Listed(HttpClient c) => (await c.GetJsonAsync<JsonElement>("/api/documents/expiring")).GetProperty("items")
            .EnumerateArray().Any(d => d.GetProperty("documentNumber").GetString() == number);

        Assert.True(await Listed(me));
        var res = await me.PostJsonAsync<JsonElement>("/api/documents/snooze", new
        {
            items = new[] { new { ownerKind = "Driver", ownerId = driver.Id, documentType = "TaxiPermit", documentNumber = number } },
        });
        var until = res.GetProperty("until").GetDateTime();
        Assert.InRange(until, DateTime.UtcNow.AddDays(5).AddMinutes(-5), DateTime.UtcNow.AddDays(5).AddMinutes(5));
        Assert.False(await Listed(me));
        Assert.True(await Listed(other));   // per user

        // a renewed document (new number) that is also out of date warns again right away
        var renewed = $"SNZ-{Data.Next()}";
        await admin.PostAsJsonAsync($"/api/drivers/{driver.Id}/documents",
            new { documentType = "TaxiPermit", documentNumber = renewed, validUntil = Day(-1) }).Ok();
        Assert.Contains((await me.GetJsonAsync<JsonElement>("/api/documents/expiring")).GetProperty("items").EnumerateArray(),
            d => d.GetProperty("documentNumber").GetString() == renewed);

        // five days later it is back
        number = renewed;
        await me.PostJsonAsync<JsonElement>("/api/documents/snooze", new
        {
            items = new[] { new { ownerKind = "Driver", ownerId = driver.Id, documentType = "TaxiPermit", documentNumber = renewed } },
        });
        Assert.False(await Listed(me));
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().DocumentSnoozes
                .Where(x => x.UserId == meId).ExecuteUpdateAsync(x => x.SetProperty(r => r.Until, DateTime.UtcNow.AddMinutes(-1)));
        Assert.True(await Listed(me));

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await me.PostAsJsonAsync("/api/documents/snooze",
            new { items = new[] { new { ownerKind = "Boat", ownerId = 1, documentType = "TaxiPermit", documentNumber = "x" } } })).StatusCode);
    }
}
