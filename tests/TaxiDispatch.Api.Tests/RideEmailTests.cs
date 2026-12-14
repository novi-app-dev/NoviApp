using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Mail;

namespace TaxiDispatch.Api.Tests;

/// <summary>Ride-end email to the company: queued on completion, sent with the route map and the invoice, retried, sent again.</summary>
[Collection(ApiCollection.Name)]
public class RideEmailTests(ApiFactory api)
{
    private record Setup(HttpClient Staff, HttpClient Admin, int DriverId, int VehicleId);

    private async Task<Setup> SetupAsync()
    {
        var admin = api.Client(api.AdminToken);
        await admin.PutAsJsonAsync("/api/invoices/settings", new
        {
            issuerName = "Taxi Test d.o.o.", address = "Dunajska cesta 1", postCity = "1000 Ljubljana", email = "info@taxi.test",
            vatPercent = 9.5m, numberPrefix = "T-", dueDays = 15,
        }).Ok();
        await admin.PutAsJsonAsync("/api/settings/ride-email", new { enabled = true }).Ok();
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        return new(api.Client((await api.NewUserAsync()).Token), admin, driver.Id, vehicle.Id);
    }

    private static async Task<(int Id, string Email)> CompanyAsync(HttpClient admin, bool withEmail = true)
    {
        var email = $"hotel{Data.Next()}@example.com";
        var c = await admin.PostJsonAsync<IdDto>("/api/companies", new
        {
            name = $"Hotel {Data.Next()}", companyType = "External", delayedPayment = true, discountPercent = 0,
            email = withEmail ? email : null,
        });
        return (c.Id, email);
    }

    private static Task<RideDto> RideAsync(HttpClient staff, int companyId, string? mailLanguage = null) =>
        staff.PostJsonAsync<RideDto>("/api/rides", new
        {
            source = "Phone", companyId, pickupAddress = "Prešernov trg 1, Ljubljana", pickupLat = 46.0514m, pickupLng = 14.5060m,
            destinationAddress = "Letališče Jožeta Pučnika", destinationLat = 46.2237m, destinationLng = 14.4576m, mailLanguage,
        });

    private async Task<int> SendDueAsync()
    {
        using var scope = api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<RideEmailService>().SendDueAsync();
    }

    private Task<List<JsonElement>> EmailsAsync(HttpClient staff, long rideId) =>
        staff.GetJsonAsync<List<JsonElement>>($"/api/rides/{rideId}/emails");

    [Fact]
    public async Task Completing_a_company_ride_sends_the_company_a_mail_with_the_map_and_the_invoice()
    {
        var s = await SetupAsync();
        var (companyId, email) = await CompanyAsync(s.Admin);
        var ride = await RideAsync(s.Staff, companyId, "de");
        Assert.Empty(await EmailsAsync(s.Staff, ride.Id));
        await Data.CompleteAsync(s.Staff, ride.Id, s.DriverId, s.VehicleId, 32.85m);

        var queued = Assert.Single(await EmailsAsync(s.Staff, ride.Id));
        Assert.Equal("Pending", queued.GetProperty("status").GetString());
        Assert.Equal(email, queued.GetProperty("toAddress").GetString());
        Assert.Equal("de", queued.GetProperty("language").GetString());
        Assert.True(queued.GetProperty("automatic").GetBoolean());

        Assert.True(await SendDueAsync() >= 1);
        var sent = Assert.Single(await EmailsAsync(s.Staff, ride.Id));
        Assert.Equal("Sent", sent.GetProperty("status").GetString());
        Assert.Equal(1, sent.GetProperty("attempts").GetInt32());

        var mail = Assert.Single(api.Smtp.To(email));
        Assert.StartsWith($"Fahrt #{ride.Id} am ", mail.Subject);
        Assert.EndsWith(" – 32,85 €", mail.Subject);
        Assert.Equal("Taxi Test d.o.o.", mail.FromName);
        Assert.Equal("info@taxi.test", mail.ReplyTo);
        Assert.Contains("Prešernov trg 1", mail.Html);
        Assert.Contains("32,85 €", mail.Html);            // German number format
        Assert.Contains("Danke, dass Sie mit uns fahren.", mail.Text);
        Assert.Contains("Geplante Route", mail.Html);       // no car track recorded → the planned route, dashed
        // receipt layout: total on top (before the map), timeline, fare block, help buttons, rating stars
        Assert.True(mail.Html.IndexOf("32,85 €", StringComparison.Ordinal) < mail.Html.IndexOf("cid:route", StringComparison.Ordinal));
        Assert.Contains("Fahrtdetails", mail.Html);
        Assert.Contains("mailto:info@taxi.test?subject=", mail.Html);
        Assert.Contains("Etwas vergessen?", mail.Html);
        Assert.Contains("http://rate.test/rate?t=", mail.Html);
        Assert.Contains("&amp;stars=5&amp;lang=de", mail.Html);

        var map = Assert.Single(mail.Attachments, a => a.ContentId == RideEmailTemplate.MapContentId);
        Assert.Equal("image/png", map.ContentType);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, map.Data[..4]);
        Assert.Contains("cid:route", mail.Html);
        var pdf = Assert.Single(mail.Attachments, a => a.ContentType == "application/pdf");
        Assert.Matches(@"^Rechnung-T-\d{4}-\d{5}\.pdf$", pdf.FileName);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Data, 0, 4));

        // the invoice the mail issued is the ride's invoice
        var invoice = await s.Staff.GetJsonAsync<JsonElement>($"/api/invoices/ride/{ride.Id}");
        Assert.Equal(pdf.FileName, $"Rechnung-{invoice.GetProperty("number").GetString()}.pdf");

        // the MIME message: HTML + text, inline picture, one attachment
        var mime = SmtpSender.Build(mail, new SmtpOptions { From = "noreply@test.local" });
        Assert.Single(mime.Attachments);
        Assert.Equal(email, mime.To.Mailboxes.Single().Address);
    }

    [Fact]
    public async Task The_cars_track_is_drawn_when_it_was_recorded()
    {
        var s = await SetupAsync();
        var (companyId, email) = await CompanyAsync(s.Admin);
        var ride = await RideAsync(s.Staff, companyId);
        await Data.CompleteAsync(s.Staff, ride.Id, s.DriverId, s.VehicleId, 20m);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
            var title = await db.Vehicles.Where(v => v.Id == s.VehicleId).Select(v => v.VehicleNumber!).FirstAsync();
            var now = DateTime.UtcNow;
            var day = now.Date;
#pragma warning disable EF1002
            await db.Database.ExecuteSqlRawAsync(
                $"CREATE TABLE IF NOT EXISTS unit_positions_{day:yyyy_MM_dd} PARTITION OF unit_positions FOR VALUES FROM " +
                $"('{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} 00:00:00+00') TO ('{day.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} 00:00:00+00')");
#pragma warning restore EF1002
            for (var i = 0; i < 5; i++)
                db.UnitPositions.Add(new UnitPosition
                {
                    RecordedAt = now.AddMilliseconds(-i), FeedUnitId = 1, UnitTitle = title, VehicleId = s.VehicleId,
                    Lat = 46.0514m + i * 0.01m, Lng = 14.5060m - i * 0.002m, Heading = 0, Status = 3,
                });
            await db.SaveChangesAsync();
        }

        await SendDueAsync();
        var mail = Assert.Single(api.Smtp.To(email));
        Assert.StartsWith($"Vožnja #{ride.Id} ", mail.Subject); // no language chosen → Slovenian
        Assert.Contains("Prevožena pot", mail.Html);
        Assert.DoesNotContain("Načrtovana pot", mail.Html);
    }

    [Fact]
    public async Task No_mail_without_a_company_email_or_when_turned_off()
    {
        var s = await SetupAsync();
        var (noEmail, _) = await CompanyAsync(s.Admin, withEmail: false);
        var ride = await RideAsync(s.Staff, noEmail);
        await Data.CompleteAsync(s.Staff, ride.Id, s.DriverId, s.VehicleId, 15m);
        Assert.Empty(await EmailsAsync(s.Staff, ride.Id));
        var send = await s.Staff.PostAsync($"/api/rides/{ride.Id}/email", null);
        Assert.Equal(HttpStatusCode.BadRequest, send.StatusCode);

        var (companyId, _) = await CompanyAsync(s.Admin);
        await s.Admin.PutAsJsonAsync("/api/settings/ride-email", new { enabled = false }).Ok();
        try
        {
            Assert.False((await s.Staff.GetJsonAsync<JsonElement>("/api/settings/ride-email")).GetProperty("enabled").GetBoolean());
            var off = await RideAsync(s.Staff, companyId);
            await Data.CompleteAsync(s.Staff, off.Id, s.DriverId, s.VehicleId, 15m);
            Assert.Empty(await EmailsAsync(s.Staff, off.Id));
        }
        finally
        {
            await s.Admin.PutAsJsonAsync("/api/settings/ride-email", new { enabled = true }).Ok();
        }

        // open ride: nothing to send yet
        var open = await RideAsync(s.Staff, companyId);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Staff.PostAsync($"/api/rides/{open.Id}/email", null)).StatusCode);
        // a language the app doesn't have
        var bad = await s.Staff.PostAsJsonAsync("/api/rides", new
        {
            source = "Phone", companyId, pickupAddress = "Prešernov trg 1", pickupLat = 46.05m, pickupLng = 14.5m, mailLanguage = "fr",
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task A_failed_send_is_tried_again_and_a_bad_address_fails_at_once()
    {
        var s = await SetupAsync();
        var (companyId, email) = await CompanyAsync(s.Admin);
        api.Smtp.FailFor[email] = new IOException("connection refused");
        var ride = await RideAsync(s.Staff, companyId);
        await Data.CompleteAsync(s.Staff, ride.Id, s.DriverId, s.VehicleId, 18m);

        await SendDueAsync();
        var first = Assert.Single(await EmailsAsync(s.Staff, ride.Id));
        Assert.Equal("Pending", first.GetProperty("status").GetString());
        Assert.Equal(1, first.GetProperty("attempts").GetInt32());
        Assert.Equal("connection refused", first.GetProperty("lastError").GetString());
        Assert.True(first.GetProperty("nextAttemptAt").GetDateTime() > DateTime.UtcNow.AddSeconds(30)); // not before a minute
        await SendDueAsync();
        Assert.Equal(1, (await EmailsAsync(s.Staff, ride.Id))[0].GetProperty("attempts").GetInt32()); // not due yet

        for (var i = 2; i <= RideEmailService.MaxAttempts; i++)
        {
            await MakeDueAsync(ride.Id);
            await SendDueAsync();
        }
        var failed = Assert.Single(await EmailsAsync(s.Staff, ride.Id));
        Assert.Equal("Failed", failed.GetProperty("status").GetString());
        Assert.Equal(RideEmailService.MaxAttempts, failed.GetProperty("attempts").GetInt32());

        // the mail server is back: "Send again" goes out at once
        api.Smtp.FailFor.TryRemove(email, out _);
        var again = await s.Staff.PostJsonAsync<JsonElement>($"/api/rides/{ride.Id}/email", null);
        Assert.Equal("Sent", again.GetProperty("status").GetString());
        Assert.False(again.GetProperty("automatic").GetBoolean());
        Assert.NotNull(again.GetProperty("createdBy").GetString());
        Assert.Single(api.Smtp.To(email));

        // an address no server accepts: failed after the first try
        var (bad, _) = await CompanyAsync(s.Admin);
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().Companies.Where(c => c.Id == bad)
                .ExecuteUpdateAsync(x => x.SetProperty(c => c.Email, "not an address"));
        var badRide = await RideAsync(s.Staff, bad);
        await Data.CompleteAsync(s.Staff, badRide.Id, s.DriverId, s.VehicleId, 18m);
        await SendDueAsync();
        var permanent = Assert.Single(await EmailsAsync(s.Staff, badRide.Id));
        Assert.Equal("Failed", permanent.GetProperty("status").GetString());
        Assert.Equal(1, permanent.GetProperty("attempts").GetInt32());
    }

    [Fact]
    public async Task Send_again_works_for_an_archived_ride()
    {
        var s = await SetupAsync();
        var (companyId, email) = await CompanyAsync(s.Admin);
        var ride = await RideAsync(s.Staff, companyId, "sr");
        await Data.CompleteAsync(s.Staff, ride.Id, s.DriverId, s.VehicleId, 25m);
        await SendDueAsync(); // the automatic one
        await s.Admin.PostJsonAsync<JsonElement>("/api/rides/archive-now?afterDays=0", null);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Staff.GetAsync($"/api/rides/{ride.Id}")).StatusCode);

        var again = await s.Staff.PostJsonAsync<JsonElement>($"/api/rides/{ride.Id}/email", null);
        Assert.Equal("Sent", again.GetProperty("status").GetString());
        Assert.Equal("sr", again.GetProperty("language").GetString()); // the language was archived with the ride
        Assert.Equal(2, (await EmailsAsync(s.Staff, ride.Id)).Count);
        var mails = api.Smtp.To(email);
        Assert.Equal(2, mails.Count);
        Assert.All(mails, m => Assert.StartsWith($"Vožnja #{ride.Id} ", m.Subject));
        Assert.Contains(mails[^1].Attachments, a => a.ContentType == "application/pdf");
    }

    [Fact]
    public async Task Orders_without_a_language_use_the_default_from_the_settings()
    {
        var s = await SetupAsync();
        var (companyId, _) = await CompanyAsync(s.Admin);
        Assert.Equal("sl", (await s.Staff.GetJsonAsync<JsonElement>("/api/settings/ride-email")).GetProperty("language").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Admin.PutAsJsonAsync("/api/settings/ride-email", new { enabled = true, language = "fr" })).StatusCode);
        try
        {
            await s.Admin.PutAsJsonAsync("/api/settings/ride-email", new { enabled = true, language = "de" }).Ok();
            var ride = await RideAsync(s.Staff, companyId);           // no language chosen
            var chosen = await RideAsync(s.Staff, companyId, "en");   // chosen on the order
            await Data.CompleteAsync(s.Staff, ride.Id, s.DriverId, s.VehicleId, 10m);
            await Data.CompleteAsync(s.Staff, chosen.Id, s.DriverId, s.VehicleId, 10m);
            Assert.Equal("de", Assert.Single(await EmailsAsync(s.Staff, ride.Id)).GetProperty("language").GetString());
            Assert.Equal("en", Assert.Single(await EmailsAsync(s.Staff, chosen.Id)).GetProperty("language").GetString());
        }
        finally
        {
            await s.Admin.PutAsJsonAsync("/api/settings/ride-email", new { enabled = true, language = "sl" }).Ok();
        }
    }

    [Fact]
    public void Map_fits_the_route_and_projects_like_the_tiles()
    {
        Assert.Equal((128d, 128d), RouteMap.Project(new MapPoint(0, 0), 0));
        var points = new[] { new MapPoint(46.0514, 14.5060), new MapPoint(46.2237, 14.4576) }; // centre → airport, ~20 km
        var (zoom, left, top) = RouteMap.Fit(points, RouteMap.Width, RouteMap.Height, RouteMap.Padding);
        Assert.InRange(zoom, 10, 12);
        foreach (var p in points)
        {
            var (x, y) = RouteMap.Project(p, zoom);
            Assert.InRange(x - left, RouteMap.Padding - 1, RouteMap.Width - RouteMap.Padding + 1);
            Assert.InRange(y - top, RouteMap.Padding - 1, RouteMap.Height - RouteMap.Padding + 1);
        }
        // one point: the closest zoom
        Assert.Equal(RouteMap.MaxZoom, RouteMap.Fit([points[0]], 600, 360, 36).Zoom);
        var tiles = RouteMap.TilesFor(zoom, left, top, RouteMap.Width, RouteMap.Height);
        Assert.InRange(tiles.Count, 4, 12);
    }

    private static async Task<(int Id, string Phone, string? Email)> AppUserAsync(HttpClient admin, bool withEmail = true,
        bool blocked = false)
    {
        var phone = $"+38641{Data.Next():D6}";
        var email = withEmail ? $"ana{Data.Next()}@example.com" : null;
        var u = await admin.PostJsonAsync<IdDto>("/api/mobile-users",
            new { phone, name = "Ana", surname = $"Novak{Data.Next()}", email, blocked });
        return (u.Id, phone, email);
    }

    private static Task<JsonElement> RideForPhoneAsync(HttpClient staff, string phone, int? companyId = null,
        int? mobileUserId = null, string? mailLanguage = null) =>
        staff.PostJsonAsync<JsonElement>("/api/rides", new
        {
            source = "Phone", companyId, passengerPhone = phone, pickupAddress = "Prešernov trg 1, Ljubljana",
            pickupLat = 46.0514m, pickupLng = 14.5060m, mobileUserId, mailLanguage,
        });

    [Fact]
    public async Task The_app_user_of_the_rides_phone_gets_the_mail()
    {
        var s = await SetupAsync();
        var appUser = await AppUserAsync(s.Admin);
        var ride = await RideForPhoneAsync(s.Staff, appUser.Phone[4..].Insert(0, "0")); // typed as 041… → normalized
        var rideId = ride.GetProperty("id").GetInt64();
        Assert.Equal(appUser.Id, ride.GetProperty("mobileUserId").GetInt32());
        Assert.StartsWith("Ana ", ride.GetProperty("mobileUser").GetString());

        await Data.CompleteAsync(s.Staff, rideId, s.DriverId, s.VehicleId, 14m);
        var queued = Assert.Single(await EmailsAsync(s.Staff, rideId));
        Assert.Equal("AppUser", queued.GetProperty("recipient").GetString());
        Assert.Equal(appUser.Email, queued.GetProperty("toAddress").GetString());

        await SendDueAsync();
        var mail = Assert.Single(api.Smtp.To(appUser.Email!));
        Assert.StartsWith("Vaša vožnja ", mail.Subject);
        Assert.Contains("Hvala, ker ste se peljali z nami, Ana.", mail.Html);
        Assert.Contains(mail.Attachments, a => a.ContentType == "application/pdf");

        // the caller lookup tells the order form to show the email language
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
        var info = await scope.ServiceProvider.GetRequiredService<TaxiDispatch.Api.Services.CallerInfoService>()
            .GetAsync(await db.MobileUsers.Where(m => m.Id == appUser.Id).Select(m => m.PhoneNumberId!.Value).FirstAsync());
        Assert.True(info!.AppUserHasEmail);
    }

    [Fact]
    public async Task Company_and_app_user_both_get_it_and_send_again_picks_the_recipient()
    {
        var s = await SetupAsync();
        var (companyId, companyEmail) = await CompanyAsync(s.Admin);
        var appUser = await AppUserAsync(s.Admin);
        var ride = await RideForPhoneAsync(s.Staff, appUser.Phone, companyId, mailLanguage: "en");
        var rideId = ride.GetProperty("id").GetInt64();
        await Data.CompleteAsync(s.Staff, rideId, s.DriverId, s.VehicleId, 30m);
        await SendDueAsync();

        var emails = await EmailsAsync(s.Staff, rideId);
        Assert.Equal(["AppUser", "Company"], emails.Select(e => e.GetProperty("recipient").GetString()).Order().ToArray());
        Assert.Contains("The ride ordered by", Assert.Single(api.Smtp.To(companyEmail)).Html);
        Assert.Contains("Thank you for riding with us, Ana.", Assert.Single(api.Smtp.To(appUser.Email!)).Html);

        // archived: Send again to the app user only
        await s.Admin.PostJsonAsync<JsonElement>("/api/rides/archive-now?afterDays=0", null);
        var again = await s.Staff.PostJsonAsync<JsonElement>($"/api/rides/{rideId}/email?to=appUser", null);
        Assert.Equal("AppUser", again.GetProperty("recipient").GetString());
        Assert.Equal(2, api.Smtp.To(appUser.Email!).Count);
        Assert.Single(api.Smtp.To(companyEmail));
    }

    [Fact]
    public async Task No_app_user_mail_without_email_when_blocked_or_with_the_companys_address()
    {
        var s = await SetupAsync();
        var noEmail = await AppUserAsync(s.Admin, withEmail: false);
        var ride = await RideForPhoneAsync(s.Staff, noEmail.Phone);
        var rideId = ride.GetProperty("id").GetInt64();
        Assert.Equal(noEmail.Id, ride.GetProperty("mobileUserId").GetInt32()); // linked, but nobody to mail
        await Data.CompleteAsync(s.Staff, rideId, s.DriverId, s.VehicleId, 10m);
        Assert.Empty(await EmailsAsync(s.Staff, rideId));
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Staff.PostAsync($"/api/rides/{rideId}/email?to=appUser", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Staff.PostAsync($"/api/rides/{rideId}/email", null)).StatusCode); // no company

        var blocked = await AppUserAsync(s.Admin, blocked: true);
        var blockedRide = await RideForPhoneAsync(s.Staff, blocked.Phone);
        Assert.Equal(JsonValueKind.Null, blockedRide.GetProperty("mobileUserId").ValueKind);
        var bad = await s.Staff.PostAsJsonAsync("/api/rides", new
        {
            source = "Phone", pickupAddress = "Prešernov trg 1", pickupLat = 46.05m, pickupLng = 14.5m, mobileUserId = blocked.Id,
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        // the id sent wins over the phone; same address as the company → one mail
        var (companyId, companyEmail) = await CompanyAsync(s.Admin);
        var sameAddress = await AppUserAsync(s.Admin);
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().MobileUsers.Where(m => m.Id == sameAddress.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(m => m.Email, companyEmail.ToUpperInvariant()));
        var shared = await RideForPhoneAsync(s.Staff, noEmail.Phone, companyId, mobileUserId: sameAddress.Id);
        var sharedId = shared.GetProperty("id").GetInt64();
        Assert.Equal(sameAddress.Id, shared.GetProperty("mobileUserId").GetInt32());
        await Data.CompleteAsync(s.Staff, sharedId, s.DriverId, s.VehicleId, 10m);
        Assert.Equal("Company", Assert.Single(await EmailsAsync(s.Staff, sharedId)).GetProperty("recipient").GetString());
    }

    private async Task MakeDueAsync(long rideId)
    {
        using var scope = api.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().RideEmails.Where(e => e.RideId == rideId)
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1)));
    }
}
