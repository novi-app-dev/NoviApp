using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Services.Mail;

namespace TaxiDispatch.Api.Tests;

/// <summary>Mail server settings in admin System settings: encrypted password, admin settings win, test email, history.</summary>
[Collection(ApiCollection.Name)]
public class MailSettingsTests(ApiFactory api)
{
    private MailSettingsStore Store => api.Services.GetRequiredService<MailSettingsStore>();

    private static object Body(string? host, string? password = null, string? user = "dev@example.com") => new
    {
        host, port = 587, security = "StartTls", userName = user, password, fromAddress = "dev@example.com",
    };

    [Fact]
    public async Task Admin_saves_the_mail_server_password_is_encrypted_and_never_shown()
    {
        var admin = api.Client(api.AdminToken);
        try
        {
            await admin.PutAsJsonAsync("/api/settings/mail", Body("smtp.example.com", "secret-app-password")).Ok();
            var dto = await admin.GetJsonAsync<JsonElement>("/api/settings/mail");
            Assert.Equal("smtp.example.com", dto.GetProperty("host").GetString());
            Assert.Equal("StartTls", dto.GetProperty("security").GetString());
            Assert.True(dto.GetProperty("hasPassword").GetBoolean());
            Assert.Equal("settings", dto.GetProperty("source").GetString());
            Assert.DoesNotContain("secret-app-password", dto.GetRawText());

            // stored encrypted, decrypted for sending
            using (var scope = api.Services.CreateScope())
            {
                var stored = await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().MailSetup.Select(m => m.Password).FirstAsync();
                Assert.NotNull(stored);
                Assert.DoesNotContain("secret-app-password", stored);
            }
            var current = await Store.CurrentAsync();
            Assert.Equal("smtp.example.com", current.Options.Host);
            Assert.Equal("secret-app-password", current.Options.Password);
            Assert.Equal("StartTls", current.Options.Security);

            // null keeps the password, "" removes it
            await admin.PutAsJsonAsync("/api/settings/mail", Body("smtp2.example.com")).Ok();
            Assert.Equal("secret-app-password", (await Store.CurrentAsync()).Options.Password);
            await admin.PutAsJsonAsync("/api/settings/mail", Body("smtp2.example.com", "")).Ok();
            Assert.False((await admin.GetJsonAsync<JsonElement>("/api/settings/mail")).GetProperty("hasPassword").GetBoolean());
            Assert.Null((await Store.CurrentAsync()).Options.Password);

            // the history lists the changes but never the password
            var history = await admin.GetJsonAsync<JsonElement>("/api/audit/settings");
            var lines = history.EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "mail_settings").ToList();
            Assert.NotEmpty(lines);
            Assert.DoesNotContain("password", string.Join(" ", lines.Select(l => l.GetRawText())));
        }
        finally
        {
            await admin.PutAsJsonAsync("/api/settings/mail", Body(null, "", user: null)).Ok();
        }
        // empty server = the server's own setting
        Assert.Equal(MailSettingsStore.SourceServer, (await Store.CurrentAsync()).Source);
    }

    [Fact]
    public async Task Only_admins_and_valid_values()
    {
        var admin = api.Client(api.AdminToken);
        var supervisor = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.GetAsync("/api/settings/mail")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.PutAsJsonAsync("/api/settings/mail", Body("x"))).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/settings/mail", new
        {
            host = "smtp.example.com", port = 70000, security = "StartTls",
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/settings/mail", new
        {
            host = "smtp.example.com", port = 587, security = "StartTls", fromAddress = "not an address",
        })).StatusCode);
        // a login without a server
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/settings/mail", Body(null, "pw"))).StatusCode);
    }

    [Fact]
    public async Task SendGrid_key_is_encrypted_never_shown_and_used_for_sending()
    {
        var admin = api.Client(api.AdminToken);
        try
        {
            // SendGrid needs a sender address
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/settings/mail",
                new { provider = "Sendgrid", port = 587, security = "Auto", apiKey = "SG.secret-key" })).StatusCode);

            await admin.PutAsJsonAsync("/api/settings/mail", new
            {
                provider = "Sendgrid", port = 587, security = "Auto", apiKey = "SG.secret-key", fromAddress = "sender@example.com",
            }).Ok();
            var dto = await admin.GetJsonAsync<JsonElement>("/api/settings/mail");
            Assert.Equal("Sendgrid", dto.GetProperty("provider").GetString());
            Assert.True(dto.GetProperty("hasApiKey").GetBoolean());
            Assert.DoesNotContain("SG.secret-key", dto.GetRawText());
            using (var scope = api.Services.CreateScope())
            {
                var stored = await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().MailSetup.Select(m => m.ApiKey).FirstAsync();
                Assert.NotNull(stored);
                Assert.DoesNotContain("SG.secret-key", stored);
            }
            var current = await Store.CurrentAsync();
            Assert.True(current.Enabled);
            Assert.Equal(Entities.MailProvider.Sendgrid, current.Provider);
            Assert.Equal("SG.secret-key", current.ApiKey);

            // the real sender goes through SendGrid's API with the key
            var handler = new SendGridClientTests.FakeHandler(System.Net.HttpStatusCode.Accepted);
            var sender = new SmtpSender(Store, new SendGridClientTests.FakeFactory(handler));
            await sender.SendAsync(new OutgoingMail(["to@example.com"], "Hi", "<p>Hi</p>", "Hi", []));
            Assert.Equal("Bearer SG.secret-key", handler.Authorization);
            Assert.Contains("sender@example.com", handler.Body);

            // null keeps the key, "" removes it (then nothing is sent)
            await admin.PutAsJsonAsync("/api/settings/mail", new { provider = "Sendgrid", port = 587, security = "Auto", fromAddress = "sender@example.com" }).Ok();
            Assert.Equal("SG.secret-key", (await Store.CurrentAsync()).ApiKey);
            await admin.PutAsJsonAsync("/api/settings/mail", new { provider = "Sendgrid", port = 587, security = "Auto", apiKey = "", fromAddress = "sender@example.com" }).Ok();
            Assert.False((await Store.CurrentAsync()).Enabled);

            // the history never holds the key
            var history = await admin.GetJsonAsync<JsonElement>("/api/audit/settings");
            var lines = string.Join(" ", history.EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "mail_settings").Select(l => l.GetRawText()));
            Assert.DoesNotContain("SG.secret-key", lines);
            Assert.DoesNotContain("api_key", lines);
        }
        finally
        {
            await admin.PutAsJsonAsync("/api/settings/mail", new { provider = "Smtp", port = 587, security = "Auto", apiKey = "", password = "" }).Ok();
        }
        Assert.Equal(MailSettingsStore.SourceServer, (await Store.CurrentAsync()).Source);
    }

    [Fact]
    public async Task Test_email_goes_out_and_reports_the_servers_error()
    {
        var admin = api.Client(api.AdminToken);
        var to = $"test{Data.Next()}@example.com";
        var ok = await admin.PostJsonAsync<JsonElement>("/api/settings/mail/test", new { to });
        Assert.True(ok.GetProperty("ok").GetBoolean());
        var mail = Assert.Single(api.Smtp.To(to));
        Assert.Equal("Test email", mail.Subject);

        var bad = $"bad{Data.Next()}@example.com";
        api.Smtp.FailFor[bad] = new IOException("5.7.9 Application-specific password required");
        var failed = await admin.PostJsonAsync<JsonElement>("/api/settings/mail/test", new { to = bad });
        Assert.False(failed.GetProperty("ok").GetBoolean());
        Assert.Contains("5.7.9", failed.GetProperty("error").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/settings/mail/test", new { to = "nope" })).StatusCode);
    }
}
