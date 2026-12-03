using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TaxiDispatch.Api.Tests;

/// <summary>HTTPS-only in production (Infrastructure/HttpsOnly.cs): redirect, HSTS, a reverse proxy's X-Forwarded-Proto.</summary>
[Collection(ApiCollection.Name)]
public class HttpsTests(ApiFactory api)
{
    private const string Url = "/api/ride-statuses";

    private static HttpClient Client(WebApplicationFactory<Program> f, string baseAddress) =>
        f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri(baseAddress) });

    [Fact]
    public async Task Plain_http_is_redirected_and_https_gets_hsts()
    {
        await using var f = api.WithWebHostBuilder(b => b.UseSetting("Https:Required", "true"));

        var http = await Client(f, "http://taxi.example").GetAsync(Url);
        Assert.Equal(HttpStatusCode.PermanentRedirect, http.StatusCode); // 308 keeps POST + body
        Assert.Equal($"https://taxi.example{Url}", http.Headers.Location?.ToString());

        var https = await Client(f, "https://taxi.example").GetAsync(Url);
        Assert.NotEqual(HttpStatusCode.PermanentRedirect, https.StatusCode);
        Assert.True(https.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task Behind_a_proxy_the_forwarded_scheme_counts()
    {
        await using var f = api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Https:Required", "true");
            b.UseSetting("Https:BehindProxy", "true");
        });
        var client = Client(f, "http://taxi.example");

        var viaProxy = new HttpRequestMessage(HttpMethod.Get, Url);
        viaProxy.Headers.Add("X-Forwarded-Proto", "https");
        var res = await client.SendAsync(viaProxy);
        Assert.NotEqual(HttpStatusCode.PermanentRedirect, res.StatusCode);
        Assert.True(res.Headers.Contains("Strict-Transport-Security"));

        Assert.Equal(HttpStatusCode.PermanentRedirect, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task Not_required_leaves_plain_http_alone()
    {
        var res = await Client(api, "http://taxi.example").GetAsync(Url);
        Assert.NotEqual(HttpStatusCode.PermanentRedirect, res.StatusCode);
        Assert.False(res.Headers.Contains("Strict-Transport-Security"));
    }
}
