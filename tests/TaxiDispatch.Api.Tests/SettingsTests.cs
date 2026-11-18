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
}
