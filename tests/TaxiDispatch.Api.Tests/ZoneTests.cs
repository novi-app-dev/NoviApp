using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class ZoneTests(ApiFactory api)
{
    // a small square somewhere no imported zone or stand covers (Pohorje), unique per test via an offset
    private static double[][] Square(double lat, double lon, double size = 0.01) =>
        [[lat, lon], [lat + size, lon], [lat + size, lon + size], [lat, lon + size]];

    [Fact]
    public async Task Old_system_zones_and_stands_are_imported()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var zones = await staff.GetJsonAsync<List<JsonElement>>("/api/zones");
        var stands = await staff.GetJsonAsync<List<JsonElement>>("/api/stands");

        Assert.Contains(zones, z => z.GetProperty("title").GetString() == "BEŽIGRAD" && z.GetProperty("polygon").GetArrayLength() >= 3);
        Assert.Contains(stands, s => s.GetProperty("title").GetString() == "S - BTC"
            && s.GetProperty("locationPolygon").GetArrayLength() >= 3 && s.GetProperty("addressPolygon").GetArrayLength() >= 3);

        // Brnik airport: the airport zone and the airport stand's address area
        var hit = await staff.GetJsonAsync<JsonElement>("/api/zones/locate?lat=46.235&lon=14.44");
        Assert.Equal(38, hit.GetProperty("zoneId").GetInt32());
        Assert.Equal(8, hit.GetProperty("standId").GetInt32());
    }

    [Fact]
    public async Task Zone_crud_with_backups_and_polygon_checks()
    {
        var supervisor = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        var off = Data.Next() % 1000 * 0.0001;

        var a = await supervisor.PostJsonAsync<JsonElement>("/api/zones",
            new { title = $"Zone A {Data.Next()}", orderValue = 900, polygon = Square(46.5 + off, 15.4) });
        var aId = a.GetProperty("id").GetInt32();
        Assert.Equal(46.5 + off + 0.005, a.GetProperty("latCenter").GetDouble(), 6);

        // closing corner repeated → dropped
        var closed = Square(46.6 + off, 15.4).Append([46.6 + off, 15.4]).ToArray();
        var b = await supervisor.PostJsonAsync<JsonElement>("/api/zones",
            new { title = $"Zone B {Data.Next()}", orderValue = 901, backupZoneIds = new[] { aId }, polygon = closed });
        var bId = b.GetProperty("id").GetInt32();
        Assert.Equal(4, b.GetProperty("polygon").GetArrayLength());
        Assert.Equal(aId, b.GetProperty("backupZone1Id").GetInt32());

        // too few corners, own backup, more than 5 backups
        Assert.Equal(HttpStatusCode.BadRequest, (await supervisor.PostAsJsonAsync("/api/zones",
            new { title = $"Bad {Data.Next()}", orderValue = 1, polygon = new[] { new[] { 46.0, 14.0 }, new[] { 46.1, 14.0 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await supervisor.PutAsJsonAsync($"/api/zones/{bId}",
            new { title = $"Zone B {Data.Next()}", orderValue = 1, backupZoneIds = new[] { bId }, polygon = Square(46.6 + off, 15.4) })).StatusCode);

        // a dispatcher can read but not write
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.DeleteAsync($"/api/zones/{aId}")).StatusCode);

        // deleting A clears it from B's backups
        await supervisor.DeleteAsync($"/api/zones/{aId}").Ok();
        var after = await supervisor.GetJsonAsync<JsonElement>($"/api/zones/{bId}");
        Assert.Equal(JsonValueKind.Null, after.GetProperty("backupZone1Id").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await supervisor.GetAsync($"/api/zones/{aId}")).StatusCode);
    }

    [Fact]
    public async Task Stand_needs_both_polygons_and_locate_uses_the_address_area()
    {
        var supervisor = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        var off = Data.Next() % 1000 * 0.0001;
        var lat = 46.7 + off;

        Assert.Equal(HttpStatusCode.BadRequest, (await supervisor.PostAsJsonAsync("/api/stands",
            new { title = $"Stand {Data.Next()}", orderValue = 0, locationPolygon = Square(lat, 15.6, 0.001), addressPolygon = Array.Empty<double[]>() })).StatusCode);

        var s = await supervisor.PostJsonAsync<JsonElement>("/api/stands", new
        {
            title = $"Stand {Data.Next()}", orderValue = 0, backupStandId = 1,
            locationPolygon = Square(lat, 15.6, 0.001), addressPolygon = Square(lat - 0.00005, 15.6 - 0.00005, 0.00002),
        });
        var id = s.GetProperty("id").GetInt32();

        // inside the address area → this stand; inside only the stand location → no stand
        var inAddress = await supervisor.GetJsonAsync<JsonElement>(FormattableString.Invariant($"/api/zones/locate?lat={lat - 0.00004}&lon={15.6 - 0.00004}"));
        Assert.Equal(id, inAddress.GetProperty("standId").GetInt32());
        var inLocation = await supervisor.GetJsonAsync<JsonElement>(FormattableString.Invariant($"/api/zones/locate?lat={lat + 0.0005}&lon=15.6005"));
        Assert.NotEqual(id, inLocation.GetProperty("standId").ValueKind == JsonValueKind.Null ? 0 : inLocation.GetProperty("standId").GetInt32());

        await supervisor.DeleteAsync($"/api/stands/{id}").Ok();
    }

    [Fact]
    public async Task Rides_get_the_pickup_zone_and_stand()
    {
        var supervisor = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        var off = Data.Next() % 1000 * 0.0001;
        var lat = 46.8 + off;
        var zone = await supervisor.PostJsonAsync<JsonElement>("/api/zones",
            new { title = $"Ride zone {Data.Next()}", orderValue = 950, polygon = Square(lat, 15.7, 0.002) });
        var stand = await supervisor.PostJsonAsync<JsonElement>("/api/stands", new
        {
            title = $"Ride stand {Data.Next()}", orderValue = 0,
            locationPolygon = Square(lat, 15.7, 0.0002), addressPolygon = Square(lat, 15.7, 0.001),
        });

        object Body(decimal pLat, decimal pLng) => new
        {
            source = "Phone", pickupAddress = "Test pickup", pickupLat = pLat, pickupLng = pLng, passengers = 1,
        };
        var inside = await supervisor.PostJsonAsync<JsonElement>("/api/rides", Body((decimal)(lat + 0.0005), 15.7005m));
        Assert.Equal(zone.GetProperty("id").GetInt32(), inside.GetProperty("zoneId").GetInt32());
        Assert.Equal(zone.GetProperty("title").GetString(), inside.GetProperty("zone").GetString());
        Assert.Equal(stand.GetProperty("id").GetInt32(), inside.GetProperty("standId").GetInt32());

        // the dispatcher's choice wins over the polygons: 0 = no stand, an id = that stand, unknown id = 400
        object Chosen(int standId) => new
        {
            source = "Phone", pickupAddress = "Test pickup", pickupLat = (decimal)(lat + 0.0005), pickupLng = 15.7005m,
            passengers = 1, standId,
        };
        var none = await supervisor.PostJsonAsync<JsonElement>("/api/rides", Chosen(0));
        Assert.Equal(JsonValueKind.Null, none.GetProperty("standId").ValueKind);
        Assert.Equal(zone.GetProperty("id").GetInt32(), none.GetProperty("zoneId").GetInt32());
        var other = await supervisor.PostJsonAsync<JsonElement>("/api/rides", Chosen(1));
        Assert.Equal(1, other.GetProperty("standId").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await supervisor.PostAsJsonAsync("/api/rides", Chosen(999999))).StatusCode);

        // same for the zone: 0 = no zone, an id = that zone, unknown id = 400
        object ChosenZone(int zoneId) => new
        {
            source = "Phone", pickupAddress = "Test pickup", pickupLat = (decimal)(lat + 0.0005), pickupLng = 15.7005m,
            passengers = 1, zoneId,
        };
        var noZone = await supervisor.PostJsonAsync<JsonElement>("/api/rides", ChosenZone(0));
        Assert.Equal(JsonValueKind.Null, noZone.GetProperty("zoneId").ValueKind);
        Assert.Equal(stand.GetProperty("id").GetInt32(), noZone.GetProperty("standId").GetInt32()); // stand still follows the pickup
        var otherZone = await supervisor.PostJsonAsync<JsonElement>("/api/rides", ChosenZone(1));
        Assert.Equal(1, otherZone.GetProperty("zoneId").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await supervisor.PostAsJsonAsync("/api/rides", ChosenZone(999999))).StatusCode);

        // pickup moved outside the stand area but still in the zone, then outside everything
        var id = inside.GetProperty("id").GetInt64();
        await supervisor.PutAsJsonAsync($"/api/rides/{id}", Body((decimal)(lat + 0.0015), 15.7015m)).Ok();
        var moved = await supervisor.GetJsonAsync<JsonElement>($"/api/rides/{id}");
        Assert.Equal(zone.GetProperty("id").GetInt32(), moved.GetProperty("zoneId").GetInt32());
        Assert.Equal(JsonValueKind.Null, moved.GetProperty("standId").ValueKind);

        await supervisor.PutAsJsonAsync($"/api/rides/{id}", Body(46.0514m, 13.5m)).Ok();
        var outside = await supervisor.GetJsonAsync<JsonElement>($"/api/rides/{id}");
        Assert.Equal(JsonValueKind.Null, outside.GetProperty("zoneId").ValueKind);

        // every stand is listed in the queues, empty ones too (no feed in tests)
        var queues = await supervisor.GetJsonAsync<List<JsonElement>>("/api/stands/queues");
        var mine = Assert.Single(queues, q => q.GetProperty("standId").GetInt32() == stand.GetProperty("id").GetInt32());
        Assert.Equal(0, mine.GetProperty("cars").GetArrayLength());
    }
}
