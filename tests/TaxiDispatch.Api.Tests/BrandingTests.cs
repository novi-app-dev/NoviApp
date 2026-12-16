using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Colour themes (installation default + per user) and the logo (built-in, admin can replace it).</summary>
[Collection(ApiCollection.Name)]
public class BrandingTests(ApiFactory api)
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private static MultipartFormDataContent File(byte[] bytes, string type = "image/png")
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return new MultipartFormDataContent { { content, "file", "logo.png" } };
    }

    [Fact]
    public async Task Default_theme_is_set_by_the_admin_and_read_by_anyone()
    {
        var anon = api.CreateClient();
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);

        var b = await anon.GetJsonAsync<JsonElement>("/api/branding");
        Assert.Equal(["light", "dark", "taxi", "contrast"], b.GetProperty("themes").EnumerateArray().Select(t => t.GetString()));

        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PutAsJsonAsync("/api/branding/theme", new { theme = "dark" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/branding/theme", new { theme = "pink" })).StatusCode);
        try
        {
            (await admin.PutAsJsonAsync("/api/branding/theme", new { theme = "taxi" })).EnsureSuccessStatusCode();
            Assert.Equal("taxi", (await anon.GetJsonAsync<JsonElement>("/api/branding")).GetProperty("defaultTheme").GetString());
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/branding/theme", new { theme = "light" })).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Installation_name_is_set_by_the_admin()
    {
        var anon = api.CreateClient();
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        Assert.Equal("TaxiDispatch", (await anon.GetJsonAsync<JsonElement>("/api/branding")).GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PutAsJsonAsync("/api/branding/name", new { name = "Novi" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/branding/name", new { name = new string('x', 41) })).StatusCode);
        try
        {
            Assert.True((await admin.PutAsJsonAsync("/api/branding/name", new { name = "  Novi " })).IsSuccessStatusCode);
            Assert.Equal("Novi", (await anon.GetJsonAsync<JsonElement>("/api/branding")).GetProperty("name").GetString());
        }
        finally
        {
            Assert.True((await admin.PutAsJsonAsync("/api/branding/name", new { name = "" })).IsSuccessStatusCode);
        }
        Assert.Equal("TaxiDispatch", (await anon.GetJsonAsync<JsonElement>("/api/branding")).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Each_user_keeps_an_own_theme()
    {
        var (_, token) = await api.NewUserAsync();
        var me = api.Client(token);
        Assert.Equal(HttpStatusCode.BadRequest, (await me.PutAsJsonAsync("/api/auth/theme", new { theme = "neon" })).StatusCode);
        Assert.True((await me.PutAsJsonAsync("/api/auth/theme", new { theme = "dark" })).IsSuccessStatusCode);
        Assert.Equal("dark", (await me.GetJsonAsync<JsonElement>("/api/auth/me")).GetProperty("theme").GetString());

        // back to the installation's default
        Assert.True((await me.PutAsJsonAsync("/api/auth/theme", new { theme = (string?)null })).IsSuccessStatusCode);
        Assert.Equal(JsonValueKind.Null, (await me.GetJsonAsync<JsonElement>("/api/auth/me")).GetProperty("theme").ValueKind);
    }

    [Fact]
    public async Task Logo_is_built_in_until_the_admin_uploads_one()
    {
        var anon = api.CreateClient();
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);

        var builtIn = await anon.GetAsync("/api/branding/logo");
        Assert.Equal(HttpStatusCode.OK, builtIn.StatusCode);
        Assert.Equal("image/svg+xml", builtIn.Content.Headers.ContentType?.MediaType);

        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PutAsync("/api/branding/logo", File(Png))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/branding/logo", File("<svg/>"u8.ToArray()))).StatusCode);
        var big = new byte[500 * 1024 + 1];
        Png.CopyTo(big, 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/branding/logo", File(big))).StatusCode);

        try
        {
            Assert.True((await admin.PutAsync("/api/branding/logo", File(Png))).IsSuccessStatusCode);
            var b = await anon.GetJsonAsync<JsonElement>("/api/branding");
            Assert.True(b.GetProperty("hasLogo").GetBoolean());
            Assert.NotEqual("default", b.GetProperty("logoVersion").GetString());
            var own = await anon.GetAsync("/api/branding/logo");
            Assert.Equal("image/png", own.Content.Headers.ContentType?.MediaType);
            Assert.Equal(Png, await own.Content.ReadAsByteArrayAsync());
        }
        finally
        {
            Assert.True((await admin.DeleteAsync("/api/branding/logo")).IsSuccessStatusCode);
        }
        var after = await anon.GetJsonAsync<JsonElement>("/api/branding");
        Assert.False(after.GetProperty("hasLogo").GetBoolean());
        Assert.Equal("image/svg+xml", (await anon.GetAsync("/api/branding/logo")).Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Dark_background_logo_falls_back_to_the_logo()
    {
        var anon = api.CreateClient();
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1];

        // nothing uploaded: dark = the built-in logo too
        Assert.Equal("image/svg+xml", (await anon.GetAsync("/api/branding/logo?dark=true")).Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PutAsync("/api/branding/logo/dark", File(Png))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/branding/logo/dark", File("<svg/>"u8.ToArray()))).StatusCode);
        try
        {
            Assert.True((await admin.PutAsync("/api/branding/logo", File(Png))).IsSuccessStatusCode);
            Assert.Equal(Png, await anon.GetByteArrayAsync("/api/branding/logo?dark=true"));   // no dark one yet → the logo

            var version = (await anon.GetJsonAsync<JsonElement>("/api/branding")).GetProperty("logoVersion").GetString();
            Assert.True((await admin.PutAsync("/api/branding/logo/dark", File(jpeg, "image/jpeg"))).IsSuccessStatusCode);
            var b = await anon.GetJsonAsync<JsonElement>("/api/branding");
            Assert.True(b.GetProperty("hasDarkLogo").GetBoolean());
            Assert.NotEqual(version, b.GetProperty("logoVersion").GetString());
            var dark = await anon.GetAsync("/api/branding/logo?dark=true");
            Assert.Equal("image/jpeg", dark.Content.Headers.ContentType?.MediaType);
            Assert.Equal(jpeg, await dark.Content.ReadAsByteArrayAsync());
            Assert.Equal(Png, await anon.GetByteArrayAsync("/api/branding/logo"));

            Assert.True((await admin.DeleteAsync("/api/branding/logo/dark")).IsSuccessStatusCode);
            Assert.False((await anon.GetJsonAsync<JsonElement>("/api/branding")).GetProperty("hasDarkLogo").GetBoolean());
            Assert.Equal(Png, await anon.GetByteArrayAsync("/api/branding/logo?dark=true"));
        }
        finally
        {
            await admin.DeleteAsync("/api/branding/logo/dark");
            Assert.True((await admin.DeleteAsync("/api/branding/logo")).IsSuccessStatusCode);
        }
    }

    [Fact]
    public async Task Driver_app_settings_carry_the_default_theme()
    {
        var s = await api.Client(api.AdminToken).GetJsonAsync<JsonElement>("/api/settings/driver-app");
        Assert.True(s.TryGetProperty("theme", out var theme));
        Assert.Contains(theme.GetString(), new[] { "light", "dark", "taxi", "contrast" });
    }
}
