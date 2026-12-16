using System.Net.Http.Json;
using TaxiDispatch.Api.Controllers;

namespace TaxiDispatch.Api.Tests;

/// <summary>Map:Center = where an empty map opens (per installation), served by /api/units/map-config.</summary>
[Collection(ApiCollection.Name)]
public class MapConfigTests(ApiFactory api)
{
    [Fact]
    public async Task Map_config_has_the_configured_center()
    {
        var def = await api.CreateClient().GetFromJsonAsync<MapConfig>("/api/units/map-config");
        Assert.Equal(MapCenter.Default, def!.Center);

        await using var f = api.WithWebHostBuilder(b => b.UseSetting("Map:Center", "48.2082, 16.3738"));
        var vienna = await f.CreateClient().GetFromJsonAsync<MapConfig>("/api/units/map-config");
        Assert.Equal([48.2082, 16.3738], vienna!.Center);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("48,2082")]          // decimal comma: read as lat 48, lng 2082 → out of range
    [InlineData("91,16")]
    [InlineData("Vienna")]
    public void Invalid_center_falls_back_to_the_default(string? text) => Assert.Equal(MapCenter.Default, MapCenter.Parse(text));
}
