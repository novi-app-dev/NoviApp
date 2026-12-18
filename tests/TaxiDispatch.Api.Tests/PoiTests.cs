using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class PoiTests(ApiFactory api)
{
    [Fact]
    public async Task Places_are_managed_by_supervisors_and_come_first_in_address_suggestions()
    {
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        var word = $"ZQX{Data.Next()}";

        Assert.Equal(HttpStatusCode.Forbidden,
            (await dispatcher.PostAsJsonAsync("/api/pois", new { title = $"{word} HOTEL", lat = 46.05, lng = 14.5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/pois", new { title = "x", lat = 95.0, lng = 14.5 })).StatusCode);

        var longer = await admin.PostJsonAsync<JsonElement>("/api/pois", new { title = $"BAR {word} VHOD", lat = 46.051, lng = 14.501 });
        var exact = await admin.PostJsonAsync<JsonElement>("/api/pois", new { title = $"  {word} ", lat = 46.0512345678, lng = 14.5 });
        Assert.Equal(word, exact.GetProperty("title").GetString());          // trimmed
        Assert.Equal(46.0512346, exact.GetProperty("lat").GetDouble());      // 7 decimals

        // admin list: every word must match
        var list = await dispatcher.GetJsonAsync<JsonElement>($"/api/pois?search={word}%20vhod");
        Assert.Equal([longer.GetProperty("id").GetInt32()],
            list.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetInt32()).ToArray());

        // suggestions: exact title first, marked as a saved place (the map / Nominatim is off in tests)
        var hits = await dispatcher.GetJsonAsync<JsonElement>($"/api/geo/search?q={word.ToLower()}&limit=6");
        var titles = hits.EnumerateArray().Select(h => h.GetProperty("displayName").GetString()!).ToArray();
        Assert.Equal([word, $"BAR {word} VHOD"], titles);
        Assert.All(hits.EnumerateArray(), h => Assert.Equal("poi", h.GetProperty("category").GetString()));

        var id = exact.GetProperty("id").GetInt32();
        await admin.PutAsJsonAsync($"/api/pois/{id}", new { title = $"{word} NEW", lat = 46.06, lng = 14.51 }).Ok();
        Assert.Equal($"{word} NEW", (await dispatcher.GetJsonAsync<JsonElement>($"/api/pois/{id}")).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/pois/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dispatcher.GetAsync($"/api/pois/{id}")).StatusCode);
    }

    [Fact]
    public async Task Places_from_the_data_set_are_found()
    {
        // places need no created_by, so a data set loads them on every database (SeedData/test/02-categories-places.sql)
        var admin = api.Client(api.AdminToken);
        var hits = await admin.GetJsonAsync<JsonElement>("/api/geo/search?q=SEEDED%20TEST%20PLACE&limit=3");
        var first = hits.EnumerateArray().First();
        Assert.Equal("SEEDED TEST PLACE", first.GetProperty("displayName").GetString());
        Assert.Equal(46.054367, first.GetProperty("lat").GetDouble(), 5);
    }

    [Fact]
    public async Task Places_closest_to_a_map_click_come_nearest_first_within_the_radius()
    {
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        // a made-up spot far from every other test place (in the Pacific): one degree of latitude ≈ 111 320 m
        var n = Data.Next() % 1000;
        double lat = -40 - n * 0.01, lng = -150;
        var word = $"NEAR{Data.Next()}";
        var at = string.Create(CultureInfo.InvariantCulture, $"lat={lat}&lng={lng}");
        async Task Add(string name, double north) =>
            await admin.PostJsonAsync<JsonElement>("/api/pois", new { title = $"{word} {name}", lat = lat + north / 111_320, lng });
        await Add("C 250", 250);
        await Add("A 20", 20);
        await Add("FAR 400", -400);   // outside 300 m
        await Add("B 100", -100);

        var hits = await dispatcher.GetJsonAsync<JsonElement>($"/api/geo/nearby?{at}");
        Assert.Equal([$"{word} A 20", $"{word} B 100", $"{word} C 250"],
            hits.EnumerateArray().Select(h => h.GetProperty("displayName").GetString()!).ToArray());
        Assert.Equal([20, 100, 250], hits.EnumerateArray().Select(h => h.GetProperty("distanceM").GetInt32()).ToArray());
        Assert.All(hits.EnumerateArray(), h => Assert.Equal("poi", h.GetProperty("category").GetString()));

        var two = await dispatcher.GetJsonAsync<JsonElement>($"/api/geo/nearby?{at}&limit=2");
        Assert.Equal(2, two.GetArrayLength());
        var wide = await dispatcher.GetJsonAsync<JsonElement>($"/api/geo/nearby?{at}&radius=500");
        Assert.Equal(4, wide.GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await dispatcher.GetAsync($"/api/geo/nearby?lat=95&lng={lng}")).StatusCode);
    }
}
