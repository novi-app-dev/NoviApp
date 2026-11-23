using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Extra stops on a ride (pickup → stop 1 → stop 2 → destination). Maps are off in tests: no route, no geocoding.</summary>
[Collection(ApiCollection.Name)]
public class RideStopTests(ApiFactory api)
{
    private static object Body(string tag, object? stops, string? destination = "Letališče Brnik") => new
    {
        source = "Phone", passengers = 1,
        pickupAddress = $"Pickup {tag}", pickupLat = 46.05m, pickupLng = 14.50m,
        destinationAddress = destination, destinationLat = destination is null ? (decimal?)null : 46.23m,
        destinationLng = destination is null ? (decimal?)null : 14.45m,
        stops,
    };

    private static List<string> Addresses(JsonElement ride) =>
        ride.GetProperty("stops").EnumerateArray().Select(s => s.GetProperty("address").GetString()!).ToList();

    [Fact]
    public async Task Stops_are_saved_in_order_edited_and_searchable()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var tag = $"stops{Data.Next()}";

        var created = await staff.PostJsonAsync<JsonElement>("/api/rides", Body(tag, new object[]
        {
            new { address = $"Petrol {tag}", lat = 46.07m, lng = 14.51m },
            new { address = "BTC, Šmartinska 152", lat = (decimal?)null, lng = (decimal?)null },
        }));
        var id = created.GetProperty("id").GetInt64();
        Assert.Equal([$"Petrol {tag}", "BTC, Šmartinska 152"], Addresses(created));
        var first = created.GetProperty("stops")[0];
        Assert.Equal(46.07m, first.GetProperty("lat").GetDecimal());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("stops")[1].GetProperty("lat").ValueKind); // geocoding off

        // board search and ride search find a stop address
        var open = await staff.GetJsonAsync<List<JsonElement>>("/api/rides/open");
        Assert.Contains(open, r => r.GetProperty("id").GetInt64() == id && r.GetProperty("stops").GetArrayLength() == 2);
        var found = await staff.GetJsonAsync<JsonElement>($"/api/rides?search=Petrol%20{tag}");
        Assert.Contains(found.GetProperty("items").EnumerateArray(), r => r.GetProperty("id").GetInt64() == id);

        // an edit without stops keeps them
        await staff.PutAsJsonAsync($"/api/rides/{id}", Body(tag, null)).Ok();
        Assert.Equal(2, Addresses(await staff.GetJsonAsync<JsonElement>($"/api/rides/{id}")).Count);

        // reorder + add a third, then drop to one
        await staff.PutAsJsonAsync($"/api/rides/{id}", Body(tag, new object[]
        {
            new { address = "BTC, Šmartinska 152" }, new { address = $"Petrol {tag}" }, new { address = "Tivoli" },
        })).Ok();
        Assert.Equal(["BTC, Šmartinska 152", $"Petrol {tag}", "Tivoli"], Addresses(await staff.GetJsonAsync<JsonElement>($"/api/rides/{id}")));

        await staff.PutAsJsonAsync($"/api/rides/{id}", Body(tag, new object[] { new { address = "Tivoli" } })).Ok();
        Assert.Equal(["Tivoli"], Addresses(await staff.GetJsonAsync<JsonElement>($"/api/rides/{id}")));

        await staff.PutAsJsonAsync($"/api/rides/{id}", Body(tag, Array.Empty<object>())).Ok();
        Assert.Empty(Addresses(await staff.GetJsonAsync<JsonElement>($"/api/rides/{id}")));
    }

    [Fact]
    public async Task At_most_three_stops_and_only_with_a_destination()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var tag = $"stopcheck{Data.Next()}";
        var four = Enumerable.Range(1, 4).Select(i => (object)new { address = $"Stop {i}" }).ToArray();

        var tooMany = await staff.PostAsJsonAsync("/api/rides", Body(tag, four));
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("At most 3 stops", await tooMany.Content.ReadAsStringAsync());

        var noDestination = await staff.PostAsJsonAsync("/api/rides", Body(tag, new object[] { new { address = "Tivoli" } }, destination: null));
        Assert.Equal(HttpStatusCode.BadRequest, noDestination.StatusCode);

        // clearing the destination of a ride that has stops (stops left out = unchanged) is refused too
        var ride = await staff.PostJsonAsync<JsonElement>("/api/rides", Body(tag, new object[] { new { address = "Tivoli" } }));
        var res = await staff.PutAsJsonAsync($"/api/rides/{ride.GetProperty("id").GetInt64()}", Body(tag, null, destination: null));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        // message in the user's language
        var sl = api.Client((await api.NewUserAsync()).Token);
        sl.DefaultRequestHeaders.AcceptLanguage.ParseAdd("sl");
        var slRes = await sl.PostAsJsonAsync("/api/rides", Body(tag, four));
        Assert.Contains("Največ 3 postanki", await slRes.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Estimate_accepts_stops()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var est = await staff.PostJsonAsync<JsonElement>("/api/rides/estimate", new
        {
            pickupLat = 46.05m, pickupLng = 14.50m, destinationLat = 46.23m, destinationLng = 14.45m,
            stops = new[] { new { lat = 46.07m, lng = 14.51m } },
        });
        Assert.True(est.GetProperty("tariffId").GetInt32() > 0); // routing off: no km, but the request is valid

        var tooMany = await staff.PostAsJsonAsync("/api/rides/estimate", new
        {
            pickupLat = 46.05m, pickupLng = 14.50m, destinationLat = 46.23m, destinationLng = 14.45m,
            stops = Enumerable.Range(0, 4).Select(_ => new { lat = 46.07m, lng = 14.51m }).ToArray(),
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
    }
}
