using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>mobile_users (app customers) + favourite addresses, admin API.</summary>
[Collection(ApiCollection.Name)]
public class MobileUserTests(ApiFactory api)
{
    [Fact]
    public async Task App_user_crud_links_the_phone_number()
    {
        var sup = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        var phone = Data.Phone();
        var tag = $"app{Data.Next()}";
        var created = await sup.PostJsonAsync<JsonElement>("/api/mobile-users", new
        {
            phone, name = "Ana", surname = tag, email = $"{tag}@Example.com", password = "secret-123", blocked = false,
        });
        var id = created.GetProperty("id").GetInt32();
        Assert.StartsWith("+386", created.GetProperty("phone").GetString());
        Assert.Equal($"{tag}@example.com", created.GetProperty("email").GetString());
        Assert.True(created.GetProperty("hasPassword").GetBoolean());
        Assert.True(created.GetProperty("active").GetBoolean());
        Assert.False(created.TryGetProperty("passwordHash", out _));

        // the call center's number row is the same customer
        var numberId = created.GetProperty("phoneNumberId").GetInt32();
        var lookup = await sup.GetJsonAsync<JsonElement>($"/api/phone-numbers/lookup/{phone}");
        Assert.Equal(numberId, lookup.GetProperty("phoneNumberId").GetInt32());

        // search, duplicate phone, deactivate
        var found = await sup.GetJsonAsync<JsonElement>($"/api/mobile-users?search={tag}");
        Assert.Equal(1, found.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await sup.PostAsJsonAsync("/api/mobile-users",
            new { phone, name = "Dup", surname = "Dup", blocked = false })).StatusCode);
        await sup.PostAsync($"/api/mobile-users/{id}/deactivate", null).Ok();
        Assert.Equal(0, (await sup.GetJsonAsync<JsonElement>($"/api/mobile-users?search={tag}")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await sup.GetJsonAsync<JsonElement>($"/api/mobile-users?search={tag}&includeInactive=true")).GetProperty("total").GetInt32());

        // client link + edit without a password keeps it
        var client = await sup.PostJsonAsync<IdDto>("/api/clients", new { name = $"Client {tag}" });
        await sup.PutAsJsonAsync($"/api/mobile-users/{id}", new { phone, name = "Ana", surname = tag, clientId = client.Id, blocked = true }).Ok();
        var after = await sup.GetJsonAsync<JsonElement>($"/api/mobile-users/{id}");
        Assert.Equal(client.Id, after.GetProperty("clientId").GetInt32());
        Assert.True(after.GetProperty("blocked").GetBoolean());
        Assert.True(after.GetProperty("hasPassword").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await sup.PutAsJsonAsync($"/api/mobile-users/{id}",
            new { phone, name = "Ana", surname = tag, clientId = 99999999, blocked = false })).StatusCode);
    }

    [Fact]
    public async Task Favourite_addresses_and_permissions()
    {
        var sup = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        var user = await sup.PostJsonAsync<IdDto>("/api/mobile-users",
            new { phone = Data.Phone(), name = "Bor", surname = $"Addr{Data.Next()}", blocked = false });
        var url = $"/api/mobile-users/{user.Id}/addresses";
        var home = await sup.PostJsonAsync<JsonElement>(url, new { label = "Home", address = "Prešernov trg 1", lat = 46.0514m, lng = 14.506m });
        await sup.PostAsJsonAsync(url, new { label = "Work", address = "BTC" }).Ok();
        var list = await sup.GetJsonAsync<List<JsonElement>>(url);
        Assert.Equal(["Home", "Work"], list.Select(a => a.GetProperty("label").GetString()).ToList());
        Assert.Equal(JsonValueKind.Null, list[1].GetProperty("lat").ValueKind);
        Assert.Equal(2, (await sup.GetJsonAsync<JsonElement>($"/api/mobile-users/{user.Id}")).GetProperty("addressCount").GetInt32());

        var homeId = home.GetProperty("id").GetInt32();
        await sup.PutAsJsonAsync($"{url}/{homeId}", new { label = "Home", address = "Kongresni trg 1", lat = 46.05m, lng = 14.5m }).Ok();
        await sup.DeleteAsync($"{url}/{homeId}").Ok();
        Assert.Single(await sup.GetJsonAsync<List<JsonElement>>(url));

        // dispatchers read, don't change
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        Assert.Single(await dispatcher.GetJsonAsync<List<JsonElement>>(url));
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PostAsJsonAsync(url, new { label = "X", address = "Y" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PostAsync($"/api/mobile-users/{user.Id}/deactivate", null)).StatusCode);
    }
}
