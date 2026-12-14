using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Mail;

namespace TaxiDispatch.Api.Tests;

/// <summary>Ride rating from the link in the ride-end email: page data, save / change, expired links, driver average, alert.</summary>
[Collection(ApiCollection.Name)]
public class RideRatingTests(ApiFactory api)
{
    private record Rated(long RideId, int DriverId, string Token);

    /// <summary>A completed company ride whose email went out; the token from its 4-star link.</summary>
    private async Task<Rated> MailedRideAsync()
    {
        var admin = api.Client(api.AdminToken);
        await admin.PutAsJsonAsync("/api/settings/ride-email", new { enabled = true }).Ok();
        var staff = api.Client((await api.NewUserAsync()).Token);
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        var email = $"rate{Data.Next()}@example.com";
        var company = await admin.PostJsonAsync<IdDto>("/api/companies", new
        {
            name = $"Hotel {Data.Next()}", companyType = "External", delayedPayment = true, discountPercent = 0, email,
        });
        var ride = await staff.PostJsonAsync<RideDto>("/api/rides", new
        {
            source = "Phone", companyId = company.Id, pickupAddress = "VODOVODNA CESTA 100", pickupLat = 46.07m, pickupLng = 14.51m,
            destinationAddress = "Letališče Jožeta Pučnika", destinationLat = 46.2237m, destinationLng = 14.4576m, mailLanguage = "en",
        });
        await Data.CompleteAsync(staff, ride.Id, driver.Id, vehicle.Id, 18m);
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<RideEmailService>().SendDueAsync();

        var mail = Assert.Single(api.Smtp.To(email));
        var link = Regex.Match(mail.Html, "href=\"(http://rate\\.test/rate\\?[^\"]*stars=4[^\"]*)\"").Groups[1].Value;
        var query = WebUtility.HtmlDecode(link);
        var token = Uri.UnescapeDataString(Regex.Match(query, "[?&]t=([^&]+)").Groups[1].Value);
        Assert.NotEmpty(token);
        return new(ride.Id, driver.Id, token);
    }

    [Fact]
    public async Task Customer_rates_changes_and_the_driver_and_dashboard_show_it()
    {
        var r = await MailedRideAsync();
        var anonymous = api.CreateClient();

        var form = await anonymous.GetJsonAsync<JsonElement>($"/api/ratings/form?t={Uri.EscapeDataString(r.Token)}");
        Assert.Equal(r.RideId, form.GetProperty("rideId").GetInt64());
        Assert.Equal("Vodovodna Cesta 100", form.GetProperty("pickup").GetString()); // capitals made readable
        Assert.Equal("Test", form.GetProperty("driver").GetString());              // first name only
        Assert.Equal(JsonValueKind.Null, form.GetProperty("stars").ValueKind);

        await anonymous.PostAsJsonAsync("/api/ratings", new { t = r.Token, stars = 4, comment = "Nice driver" }).Ok();
        form = await anonymous.GetJsonAsync<JsonElement>($"/api/ratings/form?t={Uri.EscapeDataString(r.Token)}");
        Assert.Equal(4, form.GetProperty("stars").GetInt32());
        Assert.Equal("Nice driver", form.GetProperty("comment").GetString());

        // changed to 2 stars: supervisors get the alert
        var hub = await api.HubAsync(api.AdminToken);
        var alert = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("rideRated", e => { if (e.GetProperty("rideId").GetInt64() == r.RideId) alert.TrySetResult(e); });
        await anonymous.PostAsJsonAsync("/api/ratings", new { t = r.Token, stars = 2, comment = "Late" }).Ok();
        var pushed = await alert.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, pushed.GetProperty("stars").GetInt32());
        Assert.Equal("Late", pushed.GetProperty("comment").GetString());
        await hub.DisposeAsync();

        var admin = api.Client(api.AdminToken);
        var driver = await admin.GetJsonAsync<JsonElement>($"/api/ratings/driver/{r.DriverId}");
        Assert.Equal(1, driver.GetProperty("count").GetInt32()); // one rating per mail, changed in place
        Assert.Equal(2m, driver.GetProperty("average").GetDecimal());

        var stats = await admin.GetJsonAsync<JsonElement>("/api/ratings/stats");
        Assert.True(stats.GetProperty("count").GetInt32() >= 1);
        Assert.Contains(stats.GetProperty("low").EnumerateArray(), x => x.GetProperty("rideId").GetInt64() == r.RideId);

        // staff views are for supervisors
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.GetAsync($"/api/ratings/driver/{r.DriverId}")).StatusCode);
    }

    [Fact]
    public async Task Wrong_or_expired_links_and_bad_stars_are_refused()
    {
        var r = await MailedRideAsync();
        var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.Gone, (await anonymous.GetAsync("/api/ratings/form?t=not-a-token")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await anonymous.PostAsJsonAsync("/api/ratings", new { t = "not-a-token", stars = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/ratings", new { t = r.Token, stars = 6 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/ratings", new { t = r.Token, stars = 0 })).StatusCode);

        // a link older than 7 days
        var protector = api.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("TaxiDispatch.RideRating").ToTimeLimitedDataProtector();
        var emailId = Regex.Match(protector.Unprotect(r.Token), @"\d+").Value;
        var expired = protector.Protect(emailId, DateTimeOffset.UtcNow.AddSeconds(-1));
        Assert.Equal(HttpStatusCode.Gone, (await anonymous.GetAsync($"/api/ratings/form?t={Uri.EscapeDataString(expired)}")).StatusCode);
    }

    [Theory]
    [InlineData("VODOVODNA CESTA", "Vodovodna Cesta")]
    [InlineData("MATJAŽ NOVAK", "Matjaž Novak")]
    [InlineData("TAXI ŠTEFAN D.O.O.", "Taxi Štefan d.o.o.")]
    [InlineData("Hotel Union d.o.o.", "Hotel Union d.o.o.")]
    public void Capitals_become_readable(string text, string expected) => Assert.Equal(expected, TextCase.Nice(text, "sl"));
}
