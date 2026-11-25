using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TaxiDispatch.Api.Tests;

/// <summary>Refresh cookie (15-minute access token, 12 h idle login), login lockout, and the change history of
/// companies, tariffs and users.</summary>
[Collection(ApiCollection.Name)]
public class LoginSessionTests(ApiFactory api)
{
    private const string Cookie = "taxi_refresh";

    /// <summary>A browser-like client: keeps the refresh cookie between calls.</summary>
    private HttpClient Browser() => api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    /// <summary>No cookie jar: the test sends the cookie it wants by hand.</summary>
    private HttpClient Raw() => api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private static string RefreshCookie(HttpResponseMessage res)
    {
        var header = res.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith(Cookie + "="));
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", header, StringComparison.OrdinalIgnoreCase);
        return header[(Cookie.Length + 1)..].Split(';')[0];
    }

    private static Task<HttpResponseMessage> RefreshWith(HttpClient raw, string cookie)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        req.Headers.Add("Cookie", $"{Cookie}={cookie}");
        return raw.SendAsync(req);
    }

    private static async Task<string> Title(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString()!;

    private async Task<(int Id, string Name)> NewUserAsync(int roleId = 3)
    {
        var name = "s" + Guid.NewGuid().ToString("N")[..10];
        var user = await api.Client(api.AdminToken).PostJsonAsync<IdDto>("/api/users",
            new { username = name, fullName = name, password = "test-password", roleId });
        return (user.Id, name);
    }

    [Fact]
    public async Task Refresh_cookie_renews_the_token_until_logout()
    {
        var (_, name) = await NewUserAsync();
        var browser = Browser();
        var login = await browser.PostAsJsonAsync("/api/auth/login", new { username = name, password = "test-password" });
        login.EnsureSuccessStatusCode();
        RefreshCookie(login);
        var first = await login.Content.ReadFromJsonAsync<JsonElement>();
        // a 15-minute access token
        var lifetime = first.GetProperty("expiresAt").GetDateTime().ToUniversalTime() - DateTime.UtcNow;
        Assert.InRange(lifetime.TotalMinutes, 1, 601);

        var refreshed = await browser.PostAsync("/api/auth/refresh", null);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var token = (await refreshed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var me = api.Client(token);
        Assert.Equal(name, (await me.GetJsonAsync<JsonElement>("/api/auth/me")).GetProperty("username").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/api/auth/logout", null)).StatusCode);
        var after = await browser.PostAsync("/api/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.Equal("The login has ended. Please log in again.", await Title(after));
    }

    [Fact]
    public async Task A_replaced_cookie_works_only_briefly_and_never_after_logout()
    {
        var (_, name) = await NewUserAsync();
        var raw = Raw();
        var login = await raw.PostAsJsonAsync("/api/auth/login", new { username = name, password = "test-password" });
        var a = RefreshCookie(login);

        var r1 = await RefreshWith(raw, a);
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var b = RefreshCookie(r1);
        Assert.NotEqual(a, b);

        // the other window refreshing with the same old cookie at the same moment still gets a token
        Assert.Equal(HttpStatusCode.OK, (await RefreshWith(raw, a)).StatusCode);

        // logging out with the newest cookie ends the whole login, old cookies included
        var logout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logout.Headers.Add("Cookie", $"{Cookie}={b}");
        await raw.SendAsync(logout);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshWith(raw, a)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshWith(raw, b)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshWith(raw, "made-up")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await raw.PostAsync("/api/auth/refresh", null)).StatusCode);
    }

    [Fact]
    public async Task Disabling_or_a_password_reset_ends_the_users_logins()
    {
        var admin = api.Client(api.AdminToken);
        var (id, name) = await NewUserAsync();
        var browser = Browser();
        (await browser.PostAsJsonAsync("/api/auth/login", new { username = name, password = "test-password" })).EnsureSuccessStatusCode();
        await admin.PutAsJsonAsync($"/api/users/{id}", new { username = name, fullName = name, roleId = 3, newPassword = "other-password" }).Ok();
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync("/api/auth/refresh", null)).StatusCode);

        (await browser.PostAsJsonAsync("/api/auth/login", new { username = name, password = "other-password" })).EnsureSuccessStatusCode();
        await admin.PostAsync($"/api/users/{id}/disable", null).Ok();
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync("/api/auth/refresh", null)).StatusCode);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_until_an_admin_unlocks_it()
    {
        var admin = api.Client(api.AdminToken);
        var (id, name) = await NewUserAsync();
        var anon = api.Client();
        Task<HttpResponseMessage> Login(string password) =>
            anon.PostAsJsonAsync("/api/auth/login", new { username = name, password });

        // a good login in between resets the count
        for (var i = 0; i < 4; i++) Assert.Equal("Wrong username or password", await Title(await Login("wrong")));
        (await Login("test-password")).EnsureSuccessStatusCode();
        for (var i = 0; i < 4; i++) Assert.Equal("Wrong username or password", await Title(await Login("wrong")));

        var fifth = await Login("wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, fifth.StatusCode);
        Assert.Equal("Too many wrong passwords. The account is locked for 15 min.", await Title(fifth));
        // the right password doesn't help while locked
        Assert.StartsWith("Too many wrong passwords", await Title(await Login("test-password")));
        Assert.NotEqual(JsonValueKind.Null, (await admin.GetJsonAsync<JsonElement>($"/api/users/{id}")).GetProperty("lockedUntil").ValueKind);

        // in the user's language
        var sl = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { username = name, password = "x" }) };
        sl.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("sl"));
        Assert.StartsWith("Preveč napačnih gesel", await Title(await anon.SendAsync(sl)));

        // only admins unlock
        var (_, supToken) = await api.NewUserAsync(roleId: 2);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client(supToken).PostAsync($"/api/users/{id}/unlock", null)).StatusCode);
        await admin.PostAsync($"/api/users/{id}/unlock", null).Ok();
        Assert.Equal(JsonValueKind.Null, (await admin.GetJsonAsync<JsonElement>($"/api/users/{id}")).GetProperty("lockedUntil").ValueKind);
        (await Login("test-password")).EnsureSuccessStatusCode();

        // the lockout counters leave no lines in the user's change history
        var history = await admin.GetJsonAsync<List<JsonElement>>($"/api/audit/users/{id}");
        Assert.Equal(["insert"], history.Select(e => e.GetProperty("operation").GetString()).ToList());
    }

    [Fact]
    public async Task Company_tariff_and_user_changes_are_kept()
    {
        var admin = api.Client(api.AdminToken);
        var (supId, supToken) = await api.NewUserAsync(roleId: 2);
        var sup = api.Client(supToken);

        var company = await Data.CompanyAsync(sup);
        var newName = $"Renamed {Data.Next()}";
        await sup.PutAsJsonAsync($"/api/companies/{company.Id}",
            new { name = newName, companyType = "External", delayedPayment = false, discountPercent = 5 }).Ok();
        var ch = await sup.GetJsonAsync<List<JsonElement>>($"/api/audit/companies/{company.Id}");
        Assert.Equal(["update", "insert"], ch.Select(e => e.GetProperty("operation").GetString()).ToList());
        Assert.Equal(supId, ch[0].GetProperty("changedById").GetInt32());
        var fields = ch[0].GetProperty("changes").EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);
        Assert.Equal(newName, fields["name"].GetProperty("new").GetString());
        Assert.False(fields["delayed_payment"].GetProperty("new").GetBoolean());
        Assert.False(fields.ContainsKey("updated_at"));

        var tariff = await admin.PostJsonAsync<IdDto>("/api/tariffs", new { name = $"T{Data.Next()}", startFee = 3, priceKm = 1, waitTimeHour = 10 });
        await admin.PutAsJsonAsync($"/api/tariffs/{tariff.Id}", new { name = $"T{Data.Next()}", startFee = 3.5, priceKm = 1, waitTimeHour = 10 }).Ok();
        var th = await sup.GetJsonAsync<List<JsonElement>>($"/api/audit/tariffs/{tariff.Id}");
        Assert.Equal(3.5m, th[0].GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "start_fee")
            .GetProperty("new").GetDecimal());

        // users: admins only; the password hash is never copied
        var (userId, name) = await NewUserAsync();
        await admin.PutAsJsonAsync($"/api/users/{userId}", new { username = name, fullName = "New Name", roleId = 3, newPassword = "another-pass" }).Ok();
        Assert.Equal(HttpStatusCode.Forbidden, (await sup.GetAsync($"/api/audit/users/{userId}")).StatusCode);
        var uh = await admin.GetJsonAsync<List<JsonElement>>($"/api/audit/users/{userId}");
        var pw = uh[0].GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "password_hash");
        Assert.True(pw.GetProperty("hidden").GetBoolean());
    }
}
