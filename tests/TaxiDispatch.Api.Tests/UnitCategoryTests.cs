using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Tests;

/// <summary>GET /api/units lists each car's categories (vehicle + driver) for the map's category filter.</summary>
[Collection(ApiCollection.Name)]
public class UnitCategoryTests(ApiFactory api)
{
    [Fact]
    public async Task Units_carry_their_vehicle_and_driver_categories()
    {
        var admin = api.Client(api.AdminToken);
        var tracker = api.Services.GetRequiredService<UnitTracker>();
        var categories = await admin.GetJsonAsync<JsonElement>("/api/categories");
        var driverCat = categories.EnumerateArray().First(c => c.GetProperty("typeId").GetInt32() == 1).GetProperty("id").GetInt32();
        var vehicleCat = categories.EnumerateArray().First(c => c.GetProperty("typeId").GetInt32() == 2).GetProperty("id").GetInt32();

        var title = $"K{Data.Next()}";
        var vehicle = await admin.PostJsonAsync<IdDto>("/api/vehicles", new
        {
            registration = $"LJ K{Data.Next()}", vehicleNumber = title, make = "Skoda", model = "Superb", seats = 4,
        });
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        await admin.PutAsJsonAsync($"/api/vehicles/{vehicle.Id}/categories", new[] { vehicleCat }).Ok();
        await admin.PutAsJsonAsync($"/api/drivers/{driver.Id}/categories", new[] { driverCat }).Ok();
        var plainTitle = $"K{Data.Next()}";   // a feed car that matches no vehicle

        try
        {
            tracker.Update([new(Data.Next(), title, 46.05, 14.5, 0, 0, 0, null), new(Data.Next(), plainTitle, 46.06, 14.5, 0, 0, 0, null)]);
            var units = (await admin.GetJsonAsync<JsonElement>("/api/units")).GetProperty("units").EnumerateArray().ToList();
            int[] Cats(string t) => units.First(u => u.GetProperty("title").GetString() == t)
                .GetProperty("categoryIds").EnumerateArray().Select(x => x.GetInt32()).ToArray();

            Assert.Equal(new[] { driverCat, vehicleCat }.Order(), Cats(title));
            Assert.Empty(Cats(plainTitle));
        }
        finally
        {
            tracker.Update([]);
        }
    }

    [Fact]
    public async Task Old_system_vehicles_are_not_imported_into_an_empty_database()
    {
        // ImportVehicles needs a user as created_by; the test database has none when the migrations run
        var admin = api.Client(api.AdminToken);
        var found = await admin.GetJsonAsync<JsonElement>("/api/vehicles?search=MB99JGF&includeInactive=true");
        Assert.Empty(found.GetProperty("items").EnumerateArray());
    }
}
