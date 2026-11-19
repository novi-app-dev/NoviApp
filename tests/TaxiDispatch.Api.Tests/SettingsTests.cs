using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class SettingsTests(ApiFactory api)
{
    private static string[]? TabOrder(JsonElement s) =>
        s.GetProperty("tabOrder").ValueKind == JsonValueKind.Null
            ? null : s.GetProperty("tabOrder").EnumerateArray().Select(x => x.GetString()!).ToArray();

    [Fact]
    public async Task Order_form_tab_order_is_seeded_changed_and_reset()
    {
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        const string url = "/api/settings/order-form";

        // this customer's order is seeded; every dispatcher can read it, only an admin can change it
        Assert.Equal(["pickup", "destination", "note", "company", "submit"], TabOrder(await dispatcher.GetJsonAsync<JsonElement>(url))!);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PutAsJsonAsync(url, new { tabOrder = new[] { "pickup" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(url, new { tabOrder = new[] { "pick up!" } })).StatusCode);

        try
        {
            await admin.PutAsJsonAsync(url, new { tabOrder = new[] { "phone", "pickup", "pickup", "submit" } }).Ok();
            Assert.Equal(["phone", "pickup", "submit"], TabOrder(await dispatcher.GetJsonAsync<JsonElement>(url))!);

            await admin.PutAsJsonAsync(url, new { tabOrder = (string[]?)null }).Ok();
            Assert.Null(TabOrder(await dispatcher.GetJsonAsync<JsonElement>(url)));
        }
        finally
        {
            await admin.PutAsJsonAsync(url, new { tabOrder = new[] { "pickup", "destination", "note", "company", "submit" } }).Ok();
        }
    }

    [Fact]
    public async Task Prebook_send_ahead_minutes_from_the_setting_and_per_ride()
    {
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        const string url = "/api/settings/prebook";

        var setting = await dispatcher.GetJsonAsync<JsonElement>(url);
        Assert.Equal([15, 30, 45, 60], setting.GetProperty("options").EnumerateArray().Select(x => x.GetInt32()).ToArray());
        Assert.Equal(15, setting.GetProperty("defaultMinutes").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(url, new { options = new[] { 15, 30 }, defaultMinutes = 45 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PutAsJsonAsync(url, new { options = new[] { 15 }, defaultMinutes = 15 })).StatusCode);

        object Ride(DateTime? pickupAt, int? minutes) => new
        {
            source = "Phone", pickupAddress = "Test pickup", pickupLat = 46.0514m, pickupLng = 14.506m, pickupAt, prebookAlertMinutes = minutes,
        };
        var later = DateTime.UtcNow.AddHours(3);
        var chosen = await dispatcher.PostJsonAsync<JsonElement>("/api/rides", Ride(later, 45));
        Assert.Equal(45, chosen.GetProperty("prebookAlertMinutes").GetInt32());
        var byDefault = await dispatcher.PostJsonAsync<JsonElement>("/api/rides", Ride(later, null));
        Assert.Equal(15, byDefault.GetProperty("prebookAlertMinutes").GetInt32());
        var asap = await dispatcher.PostJsonAsync<JsonElement>("/api/rides", Ride(null, 30));
        Assert.Equal(JsonValueKind.Null, asap.GetProperty("prebookAlertMinutes").ValueKind);
    }
}
