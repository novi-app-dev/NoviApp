using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Tests;

/// <summary>
/// The map's closest cars for a waiting customer: free cars by their way to the pickup, cars with a customer on board by
/// their way via that passenger's destination. OSRM is off in tests → straight line. Far from the other tests' cars.
/// </summary>
[Collection(ApiCollection.Name)]
public class ClosestCarsTests(ApiFactory api)
{
    private record Car(int FeedId, string Title, int VehicleId, int DriverId);

    private static async Task<Car> CarAsync(HttpClient admin)
    {
        var title = $"C{Data.Next()}";
        var v = await admin.PostJsonAsync<IdDto>("/api/vehicles", new
        {
            registration = $"LJ C{Data.Next()}", vehicleNumber = title, make = "Skoda", model = "Octavia", seats = 4,
        });
        var d = await Data.DriverAsync(admin, v.Id);
        return new Car(Data.Next(), title, v.Id, d.Id);
    }

    private static UnitMarker At(Car c, double lat, double lng, int status) => new(c.FeedId, c.Title, lat, lng, 0, status, 0, null);

    private static Task<RideDto> RideAsync(HttpClient staff, double lat, double lng, double? destLat = null, double? destLng = null) =>
        staff.PostJsonAsync<RideDto>("/api/rides", new
        {
            source = "Phone", pickupAddress = "Test pickup", pickupLat = lat, pickupLng = lng,
            destinationAddress = destLat is null ? null : "Far away street 1", destinationLat = destLat, destinationLng = destLng,
        });

    /// <summary>The car takes the ride and picks the passenger up: a busy car whose way runs via destLat / destLng.</summary>
    private static async Task OnBoardAsync(HttpClient staff, Car car, double lat, double lng, double? destLat, double? destLng)
    {
        var ride = await RideAsync(staff, lat, lng, destLat, destLng);
        await staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = car.DriverId, vehicleId = car.VehicleId }).Ok();
        await staff.PostAsync($"/api/rides/{ride.Id}/pickup", null).Ok();
    }

    [Fact]
    public async Task Busy_cars_count_their_way_via_the_passengers_destination()
    {
        var admin = api.Client(api.AdminToken);
        var staff = api.Client((await api.NewUserAsync()).Token);
        var tracker = api.Services.GetRequiredService<UnitTracker>();
        var lat = 48.0 + Data.Next() % 500 * 0.001;   // far from the other tests' cars
        const double lng = 16.0;
        const double km = 1 / 111.0;                   // ≈ 1 km north

        var free2 = await CarAsync(admin);      // free, 2 km away
        var free3 = await CarAsync(admin);      // free, 3 km away
        var busyFar = await CarAsync(admin);    // next to the pickup, but its passenger goes 10 km away
        var busyNear = await CarAsync(admin);   // 1 km away, its passenger gets off right at the pickup
        var toCustomer = await CarAsync(admin); // status 2: already on the way to someone → left out
        var noDest = await CarAsync(admin);     // customer on board without a destination → can't be calculated
        await OnBoardAsync(staff, busyFar, lat, lng, lat + 10 * km, lng);
        await OnBoardAsync(staff, busyNear, lat, lng, lat + 0.1 * km, lng);
        await OnBoardAsync(staff, noDest, lat, lng, null, null);

        var ride = await RideAsync(staff, lat, lng);
        try
        {
            tracker.Update([
                At(free2, lat + 2 * km, lng, 0), At(free3, lat + 3 * km, lng, 0),
                At(busyFar, lat + 0.1 * km, lng, 3), At(busyNear, lat + 1 * km, lng, 3),
                At(toCustomer, lat + 0.05 * km, lng, 2), At(noDest, lat + 0.05 * km, lng, 3),
            ]);
            var cars = await staff.GetJsonAsync<JsonElement[]>($"/api/rides/{ride.Id}/closest-cars");
            // busyNear ≈ 1 km + 0.1 km, free2 ≈ 2 km, free3 ≈ 3 km; busyFar ≈ 9.9 + 10 km is 4th → cut by the limit of 3
            Assert.Equal([busyNear.Title, free2.Title, free3.Title], cars.Select(c => c.GetProperty("title").GetString()));
            var busy = cars[0];
            Assert.True(busy.GetProperty("busy").GetBoolean());
            Assert.Equal("Far away street 1", busy.GetProperty("dropOffAddress").GetString());
            Assert.InRange(busy.GetProperty("dropOffKm").GetDecimal(), 0.8m, 1.0m);
            Assert.InRange(busy.GetProperty("distanceKm").GetDecimal(), 0.9m, 1.1m);
            Assert.False(busy.GetProperty("byRoad").GetBoolean());
            Assert.False(cars[1].GetProperty("busy").GetBoolean());
            Assert.Equal(JsonValueKind.Null, cars[1].GetProperty("dropOffKm").ValueKind);

            // with a bigger limit the far busy car comes last; status 2 and the busy car without a destination never come
            var all = (await staff.GetJsonAsync<JsonElement[]>($"/api/rides/{ride.Id}/closest-cars?limit=10"))
                .Select(c => c.GetProperty("title").GetString()).ToList();
            Assert.Equal([busyNear.Title, free2.Title, free3.Title, busyFar.Title], all);

            // only for customers without a car
            await staff.PostAsJsonAsync($"/api/rides/{ride.Id}/assign", new { driverId = free2.DriverId, vehicleId = free2.VehicleId }).Ok();
            Assert.Equal(HttpStatusCode.Conflict, (await staff.GetAsync($"/api/rides/{ride.Id}/closest-cars")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync("/api/rides/999999999/closest-cars")).StatusCode);
        }
        finally
        {
            tracker.Update([]);
        }
    }
}
