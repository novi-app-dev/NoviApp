using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class LocalizationTests(ApiFactory api)
{
    [Theory]
    [InlineData("Zone not found", "sl", "Cone ni")]
    [InlineData("Zone not found", "de", "Zone nicht gefunden")]
    [InlineData("Zone not found", "sr", "Zona nije pronađena")]
    [InlineData("Zone not found", "en", "Zone not found")]
    [InlineData("Pickup address not found: Bavarski dvor", "sl", "Naslova prevzema ni mogoče najti: Bavarski dvor")]
    [InlineData("The Title field is required.", "de", "Das Feld Title ist erforderlich.")]
    [InlineData("A ride with status picked_up can't be cancelled", "sl", "Vožnje v stanju »potnik v vozilu« ni mogoče preklicati.")]
    [InlineData("Stand location: a polygon needs at least 3 corners.", "sr", "Lokacija stajališta: poligon mora imati najmanje 3 temena.")]
    [InlineData("Something nobody translated", "sl", "Something nobody translated")]
    public void Translates_messages(string english, string lang, string expected) =>
        Assert.Equal(expected, Messages.T(english, lang));

    [Theory]
    [InlineData("sl-SI,sl;q=0.9,en;q=0.8", "sl")]
    [InlineData("de", "de")]
    [InlineData("sr-Latn", "sr")]
    [InlineData("fr, en", "en")]
    [InlineData("", "en")]
    public void Picks_the_language_from_the_request(string header, string expected)
    {
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        http.Request.Headers.AcceptLanguage = header;
        Assert.Equal(expected, Languages.FromRequest(http));
    }

    [Fact]
    public async Task Errors_come_back_in_the_requested_language()
    {
        var client = api.Client(api.AdminToken);
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/zones/999999/nope");
        // a real 400 with a validation message and a controller message
        var sl = new HttpRequestMessage(HttpMethod.Post, "/api/zones")
        {
            Content = JsonContent.Create(new { title = "", orderValue = 1, polygon = new[] { new[] { 46.0, 14.0 } } }),
        };
        sl.Headers.AcceptLanguage.ParseAdd("sl");
        var res = await client.SendAsync(sl);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Prišlo je do ene ali več napak pri preverjanju.", body.GetProperty("title").GetString());
        Assert.Contains("Polje Title je obvezno.", body.GetProperty("errors").GetRawText());

        var de = new HttpRequestMessage(HttpMethod.Get, "/api/rides/999999999/suggestion");
        de.Headers.AcceptLanguage.ParseAdd("de-DE");
        var notFound = await client.SendAsync(de);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Equal("Nicht gefunden", (await notFound.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        req.Dispose();
    }

    [Fact]
    public async Task Users_keep_their_language()
    {
        var (_, token) = await api.NewUserAsync();
        var me = api.Client(token);
        Assert.Equal("en", (await me.GetJsonAsync<JsonElement>("/api/auth/me")).GetProperty("language").GetString());

        await me.PutAsJsonAsync("/api/auth/language", new { language = "sr" }).Ok();
        Assert.Equal("sr", (await me.GetJsonAsync<JsonElement>("/api/auth/me")).GetProperty("language").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await me.PutAsJsonAsync("/api/auth/language", new { language = "fr" })).StatusCode);
    }
}
