using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Call center stands / zones strips: admin switches (both on by default) and the zone queues.</summary>
[Collection(ApiCollection.Name)]
public class CallCenterStripTests(ApiFactory api)
{
    [Fact]
    public async Task Strip_switches_are_on_by_default_and_set_by_the_admin()
    {
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);

        var s = await dispatcher.GetJsonAsync<JsonElement>("/api/settings/call-center");
        Assert.True(s.GetProperty("showStands").GetBoolean());
        Assert.True(s.GetProperty("showZones").GetBoolean());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await dispatcher.PutAsJsonAsync("/api/settings/call-center", new { showStands = false, showZones = false })).StatusCode);
        try
        {
            Assert.True((await admin.PutAsJsonAsync("/api/settings/call-center", new { showStands = false, showZones = true })).IsSuccessStatusCode);
            s = await dispatcher.GetJsonAsync<JsonElement>("/api/settings/call-center");
            Assert.False(s.GetProperty("showStands").GetBoolean());
            Assert.True(s.GetProperty("showZones").GetBoolean());
        }
        finally
        {
            Assert.True((await admin.PutAsJsonAsync("/api/settings/call-center", new { showStands = true, showZones = true })).IsSuccessStatusCode);
        }
    }

    [Fact]
    public async Task Zone_queues_list_every_zone()
    {
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        var zones = await dispatcher.GetJsonAsync<JsonElement[]>("/api/zones");
        var queues = await dispatcher.GetJsonAsync<JsonElement[]>("/api/zones/queues");
        Assert.NotEmpty(queues);
        Assert.Equal(zones.Select(z => z.GetProperty("id").GetInt32()).Order(),
            queues.Select(q => q.GetProperty("standId").GetInt32()).Order());
        Assert.All(queues, q => Assert.Equal(JsonValueKind.Array, q.GetProperty("cars").ValueKind));
    }
}
