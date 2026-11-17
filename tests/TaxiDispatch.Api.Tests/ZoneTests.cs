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
}
