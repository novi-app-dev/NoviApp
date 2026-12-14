using System.Net;
using System.Text.Json;
using TaxiDispatch.Api.Services.Mail;

namespace TaxiDispatch.Api.Tests;

/// <summary>SendGrid Web API client: the JSON SendGrid gets, and which answers are retried.</summary>
public class SendGridClientTests
{
    private static OutgoingMail Mail(params string[] to) => new(to, "Ride #1", "<p>Hi <img src=\"cid:route\"></p>", "Hi",
        [new MailAttachment("route.png", "image/png", [1, 2, 3], "route"), new MailAttachment("Racun-1.pdf", "application/pdf", [4, 5])],
        "Taxi d.o.o.", "office@taxi.example");

    private static SendGridClient Client(FakeHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://api.sendgrid.com/") });

    [Fact]
    public async Task Sends_the_mail_with_the_key_inline_map_and_pdf()
    {
        var handler = new FakeHandler(HttpStatusCode.Accepted);
        await Client(handler).SendAsync(Mail("a@example.com; b@example.com"), "sender@example.com", null, " SG.key ");

        Assert.Equal("https://api.sendgrid.com/v3/mail/send", handler.Url);
        Assert.Equal("Bearer SG.key", handler.Authorization);
        var body = JsonDocument.Parse(handler.Body!).RootElement;
        var to = body.GetProperty("personalizations")[0].GetProperty("to");
        Assert.Equal(["a@example.com", "b@example.com"], to.EnumerateArray().Select(t => t.GetProperty("email").GetString()));
        Assert.Equal("sender@example.com", body.GetProperty("from").GetProperty("email").GetString());
        Assert.Equal("Taxi d.o.o.", body.GetProperty("from").GetProperty("name").GetString());
        Assert.Equal("office@taxi.example", body.GetProperty("reply_to").GetProperty("email").GetString());
        Assert.Equal("Ride #1", body.GetProperty("subject").GetString());
        Assert.Equal(["text/plain", "text/html"], body.GetProperty("content").EnumerateArray().Select(c => c.GetProperty("type").GetString()));

        var files = body.GetProperty("attachments").EnumerateArray().ToList();
        Assert.Equal("inline", files[0].GetProperty("disposition").GetString());
        Assert.Equal("route", files[0].GetProperty("content_id").GetString());
        Assert.Equal(Convert.ToBase64String([1, 2, 3]), files[0].GetProperty("content").GetString());
        Assert.Equal("attachment", files[1].GetProperty("disposition").GetString());
        Assert.Equal("Racun-1.pdf", files[1].GetProperty("filename").GetString());
        Assert.False(files[1].TryGetProperty("content_id", out _));
    }

    [Fact]
    public async Task Bad_request_is_permanent_other_errors_are_retried()
    {
        var bad = new FakeHandler(HttpStatusCode.BadRequest, """{"errors":[{"message":"Does not contain a valid address.","field":"personalizations.0.to.0.email"}]}""");
        var e = await Assert.ThrowsAsync<PermanentMailException>(() => Client(bad).SendAsync(Mail("a@example.com"), "s@example.com", null, "k"));
        Assert.Contains("Does not contain a valid address.", e.Message);

        var forbidden = new FakeHandler(HttpStatusCode.Forbidden, """{"errors":[{"message":"The from address does not match a verified Sender Identity."}]}""");
        var f = await Assert.ThrowsAsync<HttpRequestException>(() => Client(forbidden).SendAsync(Mail("a@example.com"), "s@example.com", null, "k"));
        Assert.Contains("verified Sender Identity", f.Message);

        await Assert.ThrowsAsync<PermanentMailException>(() => Client(new FakeHandler(HttpStatusCode.Accepted))
            .SendAsync(Mail("not an address"), "s@example.com", null, "k"));
    }

    public class FakeHandler(HttpStatusCode status, string response = "") : HttpMessageHandler
    {
        public string? Url, Authorization, Body;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Url = request.RequestUri?.ToString();
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(response) };
        }
    }

    public class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false) { BaseAddress = new Uri("https://api.sendgrid.com/") };
    }
}
