using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Tests;

/// <summary>
/// Stand queue → backup stand → zone → backup zone → nearest, with fake feed cars put into the tracker (the feed is off
/// in tests). Far away from the seeded Ljubljana zones, so only this test's areas count.
/// </summary>
[Collection(ApiCollection.Name)]
public class CarSuggestionTests(ApiFactory api)
{
    private static double[][] Square(double lat, double lon, double size) =>
        [[lat, lon], [lat + size, lon], [lat + size, lon + size], [lat, lon + size]];

    private record Car(int FeedId, string Title);

    private async Task<Car> CarAsync(HttpClient admin)
    {
        var title = $"T{Data.Next()}";
        var v = await admin.PostJsonAsync<IdDto>("/api/vehicles", new
        {
            registration = $"LJ S{Data.Next()}", vehicleNumber = title, make = "Skoda", model = "Octavia", seats = 4,
        });
        await Data.DriverAsync(admin, v.Id);
        return new Car(Data.Next(), title);
    }

    private static UnitMarker At(Car c, double lat, double lon, int status = 0) => new(c.FeedId, c.Title, lat, lon, 0, status, 0, null);

    [Fact]
    public async Task Suggests_by_stand_then_zone_then_nearest()
    {
        var admin = api.Client(api.AdminToken);
        var tracker = api.Services.GetRequiredService<UnitTracker>();
        var queue = api.Services.GetRequiredService<StandQueue>();
        var lat = 47.0 + Data.Next() % 500 * 0.001;   // north of Slovenia's seeded areas
        const double lon = 15.0;

        // zone Z (0.02° square) with backup zone B next to it; stand S inside Z, its address area = most of Z
        var backupZone = await admin.PostJsonAsync<JsonElement>("/api/zones",
            new { title = $"Backup {Data.Next()}", orderValue = 990, polygon = Square(lat, lon + 0.03, 0.02) });
        var zone = await admin.PostJsonAsync<JsonElement>("/api/zones", new
        {
            title = $"Zone {Data.Next()}", orderValue = 991, polygon = Square(lat, lon, 0.02),
            backupZoneIds = new[] { backupZone.GetProperty("id").GetInt32() },
        });
        var stand = await admin.PostJsonAsync<JsonElement>("/api/stands", new
        {
            title = $"Stand {Data.Next()}", orderValue = 0,
            locationPolygon = Square(lat + 0.001, lon + 0.001, 0.001), addressPolygon = Square(lat, lon, 0.015),
        });
        var standTitle = stand.GetProperty("title").GetString();
        var zoneTitle = zone.GetProperty("title").GetString();

        var atStand = await CarAsync(admin);    // waiting at the stand
        var inZone = await CarAsync(admin);     // free inside the zone, not at the stand
        var inBackup = await CarAsync(admin);   // free inside the backup zone
        var far = await CarAsync(admin);        // far away
        var pickupLat = lat + 0.005;
        var pickupLon = lon + 0.005;
        var url = FormattableString.Invariant($"/api/units/suggest?lat={pickupLat}&lng={pickupLon}");

        async Task<JsonElement> Suggest(params UnitMarker[] units)
        {
            tracker.Update(units);
            await queue.UpdateAsync(units, DateTime.UtcNow);
            return await admin.GetJsonAsync<JsonElement>(url);
        }
        static (string Source, string? Title, string? Area) Read(JsonElement s) => (
            s.GetProperty("source").GetString()!,
            s.GetProperty("car").ValueKind == JsonValueKind.Null ? null : s.GetProperty("car").GetProperty("title").GetString(),
            s.GetProperty("area").GetString());

        try
        {
            var stdPos = (lat + 0.0015, lon + 0.0015);
            var zonePos = (lat + 0.018, lon + 0.018);     // inside Z, outside the stand
            var backupPos = (lat + 0.01, lon + 0.04);
            var farPos = (lat + 0.3, lon + 0.3);

            // 1. first in the stand's queue wins, even though the zone car is not farther
            var s1 = await Suggest(At(atStand, stdPos.Item1, stdPos.Item2), At(inZone, zonePos.Item1, zonePos.Item2),
                At(inBackup, backupPos.Item1, backupPos.Item2), At(far, farPos.Item1, farPos.Item2));
            Assert.Equal(("Stand", atStand.Title, standTitle), Read(s1));
            Assert.Equal(1, s1.GetProperty("queuePosition").GetInt32());

            // 3. stand car busy → fastest car in the zone
            var s2 = await Suggest(At(atStand, stdPos.Item1, stdPos.Item2, status: 2), At(inZone, zonePos.Item1, zonePos.Item2),
                At(inBackup, backupPos.Item1, backupPos.Item2), At(far, farPos.Item1, farPos.Item2));
            Assert.Equal(("Zone", inZone.Title, zoneTitle), Read(s2));

            // 4. no car in the zone → backup zone
            var s3 = await Suggest(At(inBackup, backupPos.Item1, backupPos.Item2), At(far, farPos.Item1, farPos.Item2));
            Assert.Equal(("BackupZone", inBackup.Title, backupZone.GetProperty("title").GetString()), Read(s3));

            // zone distance limit 500 m: the backup zone car (~2.7 km) is out of reach → nearest anywhere
            await admin.PutAsJsonAsync($"/api/zones/{zone.GetProperty("id").GetInt32()}", new
            {
                title = zoneTitle, orderValue = 991, polygon = Square(lat, lon, 0.02), autodispatchDistanceLimit = 500,
                backupZoneIds = new[] { backupZone.GetProperty("id").GetInt32() },
            }).Ok();
            var s4 = await Suggest(At(inBackup, backupPos.Item1, backupPos.Item2), At(far, farPos.Item1, farPos.Item2));
            Assert.Equal(("Nearest", inBackup.Title, null), Read(s4));

            // 5. nothing free → none
            var s5 = await Suggest(At(far, farPos.Item1, farPos.Item2, status: 3));
            Assert.Equal(("None", null, null), Read(s5));

            // a saved waiting ride uses its own stand / zone
            var ride = await admin.PostJsonAsync<JsonElement>("/api/rides", new
            {
                source = "Phone", pickupAddress = "Test pickup", pickupLat = (decimal)pickupLat, pickupLng = (decimal)pickupLon,
            });
            tracker.Update([At(atStand, stdPos.Item1, stdPos.Item2), At(far, farPos.Item1, farPos.Item2)]);
            await queue.UpdateAsync(tracker.Current.Units, DateTime.UtcNow);
            var forRide = await admin.GetJsonAsync<JsonElement>($"/api/rides/{ride.GetProperty("id").GetInt64()}/suggestion");
            Assert.Equal(("Stand", atStand.Title, standTitle), Read(forRide));
        }
        finally
        {
            tracker.Update([]);
            await queue.UpdateAsync([], DateTime.UtcNow.AddMinutes(5));
        }
    }
}
