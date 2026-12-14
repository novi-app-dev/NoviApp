using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Bots;
using TaxiDispatch.Api.Services.Geo;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Tests;

/// <summary>Ordering a taxi through the chat bots: the conversation, status updates, cancel, rating, webhooks and settings.</summary>
[Collection(ApiCollection.Name)]
public class ChatBotTests(ApiFactory api)
{
    // ---- Telegram helpers ----

    private async Task<string> TelegramSecretAsync()
    {
        var admin = api.Client(api.AdminToken);
        await admin.PutAsJsonAsync("/api/settings/bots/telegram", new { enabled = true, token = "123:test-token" }).Ok();
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
        return (await db.ChatBots.AsNoTracking().FirstAsync(b => b.Channel == ChatChannel.Telegram)).WebhookSecret!;
    }

    private static long _update = 1000;

    private async Task<HttpResponseMessage> TelegramAsync(string secret, object update, string? header = null)
    {
        var c = api.CreateClient();
        c.DefaultRequestHeaders.Add("X-Telegram-Bot-Api-Secret-Token", header ?? secret);
        return await c.PostAsJsonAsync($"/api/bots/telegram/{secret}", update);
    }

    private static object From(long chatId) => new { id = chatId, first_name = "Ana", last_name = "Novak", language_code = "en" };

    private Task Text(string secret, long chatId, string text) => TelegramAsync(secret, new
    {
        update_id = Interlocked.Increment(ref _update),
        message = new { message_id = 1, chat = new { id = chatId, type = "private" }, from = From(chatId), text },
    }).Ok();

    private Task Contact(string secret, long chatId, string phone, long? userId = null) => TelegramAsync(secret, new
    {
        update_id = Interlocked.Increment(ref _update),
        message = new
        {
            message_id = 1, chat = new { id = chatId, type = "private" }, from = From(chatId),
            contact = new { phone_number = phone, user_id = userId ?? chatId },
        },
    }).Ok();

    private Task Location(string secret, long chatId, double lat, double lng) => TelegramAsync(secret, new
    {
        update_id = Interlocked.Increment(ref _update),
        message = new { message_id = 1, chat = new { id = chatId, type = "private" }, from = From(chatId), location = new { latitude = lat, longitude = lng } },
    }).Ok();

    private Task Tap(string secret, long chatId, string data) => TelegramAsync(secret, new
    {
        update_id = Interlocked.Increment(ref _update),
        callback_query = new { id = "cb" + Data.Next(), from = From(chatId), message = new { message_id = 1, chat = new { id = chatId, type = "private" } }, data },
    }).Ok();

    /// <summary>The bot's last message to this Telegram chat.</summary>
    private JsonElement Last(long chatId) =>
        api.Chat.To(chatId.ToString()).Last(s => s.Url.EndsWith("/sendMessage")).Json;

    private int Count(long chatId) => api.Chat.To(chatId.ToString()).Count(s => s.Url.EndsWith("/sendMessage"));

    private static string TextOf(JsonElement m) => m.GetProperty("text").GetString()!;

    private static List<string> Callbacks(JsonElement m) =>
        m.TryGetProperty("reply_markup", out var rm) && rm.TryGetProperty("inline_keyboard", out var rows)
            ? [.. rows.EnumerateArray().SelectMany(r => r.EnumerateArray()).Select(b => b.GetProperty("callback_data").GetString()!)]
            : [];

    /// <summary>A chat that has ordered a ride from a shared location without a destination; returns the ride id.</summary>
    private async Task<(long ChatId, string Phone, long RideId)> OrderAsync(string secret)
    {
        var chatId = 7_000_000_000L + Data.Next();
        var phone = "38641" + Data.Next().ToString("D6");
        await Text(secret, chatId, "/start");
        await Contact(secret, chatId, phone);
        await Location(secret, chatId, 46.0569, 14.5058);
        await Tap(secret, chatId, "skip");
        await Tap(secret, chatId, "order");
        var id = long.Parse(Regex.Match(TextOf(Last(chatId)), @"no\. (\d+)").Groups[1].Value);
        return (chatId, "+" + phone, id);
    }

    private async Task WatchAsync()
    {
        using var scope = api.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ChatRideWatcher>().RunAsync();
    }

    // ---- tests ----

    [Fact]
    public async Task Telegram_conversation_orders_an_immediate_ride_and_the_customer_can_cancel_it()
    {
        var secret = await TelegramSecretAsync();
        var chatId = 7_100_000_000L + Data.Next();
        var phone = "38641" + Data.Next().ToString("D6");

        await Text(secret, chatId, "/start");
        var hello = Last(chatId);
        Assert.Contains("share your phone number", TextOf(hello));
        Assert.Contains("request_contact", hello.GetRawText());

        // a forwarded contact (someone else's number) doesn't count
        await Contact(secret, chatId, phone, userId: 1);
        Assert.Contains("your own phone number", TextOf(Last(chatId)));

        await Contact(secret, chatId, phone);
        var askPickup = Last(chatId);
        Assert.Contains("Where should we pick you up?", TextOf(askPickup));
        Assert.Contains("request_location", askPickup.GetRawText());

        await Location(secret, chatId, 46.0569, 14.5058);
        var askDestination = Last(chatId);
        Assert.Contains("Pickup: 46.05690, 14.50580", TextOf(askDestination));   // no Nominatim in tests: the coordinates
        Assert.Equal(["skip"], Callbacks(askDestination));

        await Tap(secret, chatId, "skip");
        var confirm = Last(chatId);
        Assert.Contains("Destination: not given", TextOf(confirm));
        Assert.Contains("Ordering for later isn't possible", TextOf(confirm));
        Assert.Equal(["order", "change", "cancel"], Callbacks(confirm));

        await Tap(secret, chatId, "order");
        var ordered = Last(chatId);
        var rideId = long.Parse(Regex.Match(TextOf(ordered), @"no\. (\d+)").Groups[1].Value);
        Assert.Equal(["cancelride"], Callbacks(ordered));

        var admin = api.Client(api.AdminToken);
        var ride = await admin.GetJsonAsync<JsonElement>($"/api/rides/{rideId}");
        Assert.Equal("Telegram", ride.GetProperty("source").GetString());
        Assert.Equal("Ordered", ride.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, ride.GetProperty("pickupAt").ValueKind);   // as soon as possible, never pre-booked
        Assert.Equal("+" + phone, ride.GetProperty("passengerPhone").GetString());
        Assert.Equal("Ana Novak", ride.GetProperty("passengerName").GetString());

        // writing again while the ride is open: its status, no second order
        await Text(secret, chatId, "hello?");
        Assert.Contains($"Your ride no. {rideId} is ordered", TextOf(Last(chatId)));
        var open = await admin.GetJsonAsync<JsonElement>($"/api/rides?phone=%2B{phone}");
        Assert.Equal(1, open.GetProperty("total").GetInt32());

        await Tap(secret, chatId, "cancelride");
        Assert.Contains("Your ride is cancelled", TextOf(Last(chatId)));
        Assert.Equal("Cancelled", (await admin.GetJsonAsync<JsonElement>($"/api/rides/{rideId}")).GetProperty("status").GetString());

        // the watcher has nothing more to say about it
        var before = Count(chatId);
        await WatchAsync();
        Assert.Equal(before, Count(chatId));

        // the next order offers the last pickup as a button
        await Text(secret, chatId, "hi");
        var again = Last(chatId);
        Assert.Contains("46.05690, 14.50580", again.GetRawText());
    }

    [Fact]
    public async Task Status_updates_go_out_once_and_the_customer_rates_the_ride_in_the_chat()
    {
        var secret = await TelegramSecretAsync();
        var (chatId, _, rideId) = await OrderAsync(secret);
        var admin = api.Client(api.AdminToken);
        var staff = api.Client((await api.NewUserAsync()).Token);
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);

        // offered to the driver: still "looking" for the customer
        await staff.PostAsJsonAsync($"/api/rides/{rideId}/assign", new { driverId = driver.Id, vehicleId = vehicle.Id }).Ok();
        var count = Count(chatId);
        await WatchAsync();
        Assert.Equal(count, Count(chatId));

        await staff.PostAsync($"/api/rides/{rideId}/confirm", null).Ok();
        await WatchAsync();
        var assigned = TextOf(Last(chatId));
        Assert.Contains("A car is on the way: LJT", assigned);
        Assert.Contains("Skoda Octavia", assigned);
        Assert.Contains("driver Test", assigned);
        Assert.Contains("See where your car is: http://rate.test/track?t=", assigned);
        Assert.Equal(["cancelride"], Callbacks(Last(chatId)));
        await WatchAsync();
        Assert.Equal(count + 1, Count(chatId));   // once

        await staff.PostAsync($"/api/rides/{rideId}/pickup", null).Ok();
        await WatchAsync();
        Assert.Equal("Have a nice ride!", TextOf(Last(chatId)));

        // passenger in the car: no cancelling any more
        await Text(secret, chatId, "status");
        Assert.Contains("is under way", TextOf(Last(chatId)));
        Assert.Empty(Callbacks(Last(chatId)));

        await staff.PostAsJsonAsync($"/api/rides/{rideId}/complete", new { finalPrice = 12.5m }).Ok();
        await WatchAsync();
        var done = Last(chatId);
        Assert.Contains("Price: €12.50", TextOf(done));
        Assert.Equal(["rate:1", "rate:2", "rate:3", "rate:4", "rate:5"], Callbacks(done));

        await Tap(secret, chatId, "rate:2");
        Assert.Contains("Add a comment", TextOf(Last(chatId)));
        await Text(secret, chatId, "The car was late");
        Assert.Equal("Thank you for your comment.", TextOf(Last(chatId)));

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
        var rating = await db.RideRatings.AsNoTracking().SingleAsync(r => r.RideId == rideId);
        Assert.Equal(2, rating.Stars);
        Assert.Equal("The car was late", rating.Comment);
        Assert.Equal(driver.Id, rating.DriverId);
        Assert.NotNull(rating.ChatSessionId);
        Assert.Null(rating.RideEmailId);
    }

    [Fact]
    public async Task Typed_address_with_several_matches_offers_buttons()
    {
        var secret = await TelegramSecretAsync();
        var admin = api.Client(api.AdminToken);
        var word = "Chattest" + Data.Next();
        await admin.PostAsJsonAsync("/api/pois", new { title = word + " Hotel", lat = 46.05, lng = 14.50 }).Ok();
        await admin.PostAsJsonAsync("/api/pois", new { title = word + " Hostel", lat = 46.06, lng = 14.51 }).Ok();

        var chatId = 7_200_000_000L + Data.Next();
        await Text(secret, chatId, "hi");
        await Contact(secret, chatId, "38641" + Data.Next().ToString("D6"));
        await Text(secret, chatId, "ab");
        Assert.Contains("at least 3 letters", TextOf(Last(chatId)));
        await Text(secret, chatId, word);
        var choices = Last(chatId);
        Assert.Contains("more than one place", TextOf(choices));
        Assert.Equal(["pick:0", "pick:1", "retype"], Callbacks(choices));
        await Tap(secret, chatId, "pick:1");
        Assert.Contains("Pickup: " + word + " Hostel", TextOf(Last(chatId)));
    }

    [Fact]
    public async Task Blocked_phone_cannot_order_in_the_chat()
    {
        var secret = await TelegramSecretAsync();
        var admin = api.Client(api.AdminToken);
        var phone = "38641" + Data.Next().ToString("D6");
        await admin.PostAsJsonAsync("/api/mobile-users", new { phone = "+" + phone, name = "Bad", surname = "Customer", blocked = true }).Ok();

        var chatId = 7_300_000_000L + Data.Next();
        await Text(secret, chatId, "/start");
        await Contact(secret, chatId, phone);
        Assert.Contains(api.Chat.To(chatId.ToString()), s => TextOf(s.Json).Contains("can't take orders from this number"));
        var before = Count(chatId);
        await Location(secret, chatId, 46.05, 14.5);
        // the refusal (+ "Please call us: …" when the company phone is set), never a pickup question
        var after = api.Chat.To(chatId.ToString()).Where(x => x.Url.EndsWith("/sendMessage")).Skip(before).Select(x => TextOf(x.Json)).ToList();
        Assert.Contains(after, t => t.Contains("can't take orders"));
        Assert.DoesNotContain(after, t => t.Contains("Pickup:"));
        using var scope = api.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().Rides.AnyAsync(r => r.PassengerPhone == "+" + phone));
    }

    [Fact]
    public async Task Telegram_webhook_needs_the_secret()
    {
        var secret = await TelegramSecretAsync();
        var update = new { update_id = 1, message = new { message_id = 1, chat = new { id = 1, type = "private" }, text = "hi" } };
        Assert.Equal(HttpStatusCode.Unauthorized, (await TelegramAsync(secret, update, header: "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().PostAsJsonAsync("/api/bots/telegram/wrong", update)).StatusCode);
    }

    [Fact]
    public async Task WhatsApp_verifies_the_webhook_checks_signatures_and_knows_the_phone()
    {
        var admin = api.Client(api.AdminToken);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync("/api/settings/bots/whatsapp", new { enabled = true, token = "wa-token" })).StatusCode);
        await admin.PutAsJsonAsync("/api/settings/bots/whatsapp",
            new { enabled = true, token = "wa-token", appSecret = "wa-secret", phoneNumberId = "10001" }).Ok();
        var bots = await admin.GetJsonAsync<JsonElement>("/api/settings/bots");
        var wa = bots.EnumerateArray().First(b => b.GetProperty("channel").GetString() == "Whatsapp");
        Assert.True(wa.GetProperty("hasToken").GetBoolean());
        Assert.True(wa.GetProperty("hasAppSecret").GetBoolean());
        Assert.DoesNotContain("wa-token", bots.GetRawText());
        Assert.DoesNotContain("wa-secret", bots.GetRawText());
        var verify = wa.GetProperty("verifyToken").GetString()!;

        var anon = api.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await anon.GetAsync("/api/bots/whatsapp?hub.mode=subscribe&hub.verify_token=wrong&hub.challenge=42")).StatusCode);
        Assert.Equal("42", await anon.GetStringAsync($"/api/bots/whatsapp?hub.mode=subscribe&hub.verify_token={Uri.EscapeDataString(verify)}&hub.challenge=42"));

        var from = "38640" + Data.Next().ToString("D6");
        var body = JsonSerializer.Serialize(new
        {
            @object = "whatsapp_business_account",
            entry = new[] { new { changes = new[] { new { value = new
            {
                contacts = new[] { new { wa_id = from, profile = new { name = "Marko" } } },
                messages = new[] { new { from, type = "text", text = new { body = "Hi" } } },
            } } } } },
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostSigned(anon, "/api/bots/whatsapp", body, "X-Hub-Signature-256", "sha256=00")).StatusCode);
        var signature = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData("wa-secret"u8.ToArray(), Encoding.UTF8.GetBytes(body)));
        await PostSigned(anon, "/api/bots/whatsapp", body, "X-Hub-Signature-256", signature).Ok();

        // the phone comes with the message: straight to the pickup question with the location request
        var sent = api.Chat.To(from).Last();
        Assert.EndsWith("/10001/messages", sent.Url);
        Assert.Equal("location_request_message", sent.Json.GetProperty("interactive").GetProperty("type").GetString());
        using var scope = api.Services.CreateScope();
        var session = await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().ChatSessions.AsNoTracking()
            .SingleAsync(s => s.Channel == ChatChannel.Whatsapp && s.ChatId == from);
        Assert.Equal("+" + from, session.Phone);
        Assert.Equal("Marko", session.DisplayName);
    }

    [Fact]
    public async Task Viber_welcomes_with_share_phone_and_checks_signatures()
    {
        var admin = api.Client(api.AdminToken);
        await admin.PutAsJsonAsync("/api/settings/bots/viber", new { enabled = true, token = "viber-token" }).Ok();
        string secret;
        using (var scope = api.Services.CreateScope())
            secret = (await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().ChatBots.AsNoTracking()
                .FirstAsync(b => b.Channel == ChatChannel.Viber)).WebhookSecret!;
        var anon = api.CreateClient();
        var user = "vU" + Data.Next() + "==";
        string Sign(string b) => Convert.ToHexStringLower(HMACSHA256.HashData("viber-token"u8.ToArray(), Encoding.UTF8.GetBytes(b)));

        var started = JsonSerializer.Serialize(new { @event = "conversation_started", user = new { id = user, name = "Marko", language = "sl" } });
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await PostSigned(anon, $"/api/bots/viber/{secret}", started, "X-Viber-Content-Signature", "00")).StatusCode);
        var res = await PostSigned(anon, $"/api/bots/viber/{secret}", started, "X-Viber-Content-Signature", Sign(started));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var welcome = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("Pozdravljeni", welcome.GetProperty("text").GetString());   // Slovenian from the app's language
        Assert.Equal("share-phone", welcome.GetProperty("keyboard").GetProperty("Buttons")[0].GetProperty("ActionType").GetString());

        var contact = JsonSerializer.Serialize(new
        {
            @event = "message", sender = new { id = user, name = "Marko", language = "sl" },
            message = new { type = "contact", contact = new { phone_number = "38641" + Data.Next().ToString("D6") } },
        });
        await PostSigned(anon, $"/api/bots/viber/{secret}", contact, "X-Viber-Content-Signature", Sign(contact)).Ok();
        var sent = api.Chat.To(user).Last();
        Assert.EndsWith("/send_message", sent.Url);
        Assert.Contains("location-picker", sent.Body);
    }

    [Fact]
    public async Task Bot_settings_are_for_admins_only()
    {
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.GetAsync("/api/settings/bots")).StatusCode);
        var admin = api.Client(api.AdminToken);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync("/api/settings/bots/signal", new { enabled = false })).StatusCode);
        await TelegramSecretAsync();
        var tg = await admin.PostJsonAsync<JsonElement>("/api/settings/bots/telegram/connect", new { });
        Assert.Equal("@test_taxi_bot", tg.GetProperty("botName").GetString());
        Assert.True(tg.GetProperty("polling").GetBoolean());   // App:PublicUrl is plain http in tests
    }

    private static Task<HttpResponseMessage> PostSigned(HttpClient c, string url, string body, string header, string signature)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        req.Headers.Add(header, signature);
        return c.SendAsync(req);
    }

    /// <summary>The token from the "See where your car is" link in the chat's last message.</summary>
    private string TrackToken(long chatId)
    {
        var link = Regex.Match(TextOf(Last(chatId)), @"http://rate\.test/track\?t=([^&\s]+)&lang=en").Groups[1].Value;
        Assert.NotEmpty(link);
        return Uri.UnescapeDataString(link);
    }

    [Fact]
    public async Task Tracking_page_routes_through_the_passenger_still_in_the_car()
    {
        var secret = await TelegramSecretAsync();
        var (chatId, _, rideId) = await OrderAsync(secret);
        var admin = api.Client(api.AdminToken);
        var staff = api.Client((await api.NewUserAsync()).Token);
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        var number = (await admin.GetJsonAsync<JsonElement>($"/api/vehicles/{vehicle.Id}")).GetProperty("vehicleNumber").GetString()!;

        // the car already drives someone to the airport
        var first = await Data.RideAsync(staff, destination: "Letališče Jožeta Pučnika");
        await staff.PostAsJsonAsync($"/api/rides/{first.Id}/assign", new { driverId = driver.Id, vehicleId = vehicle.Id }).Ok();
        await staff.PostAsync($"/api/rides/{first.Id}/pickup", null).Ok();

        await staff.PostAsJsonAsync($"/api/rides/{rideId}/assign", new { driverId = driver.Id, vehicleId = vehicle.Id }).Ok();
        await staff.PostAsync($"/api/rides/{rideId}/confirm", null).Ok();
        await WatchAsync();
        var token = TrackToken(chatId);
        var anon = api.CreateClient();
        string Url() => "/api/track?t=" + Uri.EscapeDataString(token);

        // no live position yet: the car, but no route or time
        var noFeed = await anon.GetJsonAsync<JsonElement>(Url());
        Assert.Equal("Coming", noFeed.GetProperty("stage").GetString());
        Assert.StartsWith("LJT", noFeed.GetProperty("car").GetProperty("plate").GetString());
        Assert.Equal("Test", noFeed.GetProperty("car").GetProperty("driver").GetString());
        Assert.Empty(noFeed.GetProperty("legs").EnumerateArray());

        var tracker = api.Services.GetRequiredService<UnitTracker>();
        try
        {
            tracker.Update([new UnitMarker(1, number, 46.10, 14.52, 0, 3, 0, null)]);
            var coming = await anon.GetJsonAsync<JsonElement>(Url());
            var legs = coming.GetProperty("legs").EnumerateArray().ToList();
            Assert.Equal(["Other", "Pickup"], legs.Select(l => l.GetProperty("kind").GetString()));
            // car → the passenger's destination → this customer (no OSRM in tests: straight lines, no time)
            Assert.Equal([46.10, 14.52], legs[0].GetProperty("line")[0].EnumerateArray().Select(x => x.GetDouble()));
            Assert.Equal(46.2237, legs[0].GetProperty("line")[1][0].GetDouble(), 4);
            Assert.Equal(46.2237, legs[1].GetProperty("line")[0][0].GetDouble(), 4);
            Assert.Equal(46.0569, legs[1].GetProperty("line")[1][0].GetDouble(), 4);
            Assert.False(legs[0].GetProperty("routed").GetBoolean());
            Assert.Equal(JsonValueKind.Null, coming.GetProperty("minutes").ValueKind);

            // the first passenger got out: straight to the customer
            await staff.PostAsJsonAsync($"/api/rides/{first.Id}/complete", new { finalPrice = 30m }).Ok();
            var direct = await anon.GetJsonAsync<JsonElement>(Url());
            Assert.Equal(["Pickup"], direct.GetProperty("legs").EnumerateArray().Select(l => l.GetProperty("kind").GetString()));

            tracker.Update([new UnitMarker(1, number, 46.0570, 14.5059, 0, 2, 0, null)]);
            Assert.Equal("Arrived", (await anon.GetJsonAsync<JsonElement>(Url())).GetProperty("stage").GetString());

            await staff.PostAsync($"/api/rides/{rideId}/pickup", null).Ok();
            Assert.Equal("OnBoard", (await anon.GetJsonAsync<JsonElement>(Url())).GetProperty("stage").GetString());

            // finished: no car position any more
            await staff.PostAsJsonAsync($"/api/rides/{rideId}/complete", new { finalPrice = 10m }).Ok();
            var done = await anon.GetJsonAsync<JsonElement>(Url());
            Assert.Equal("Finished", done.GetProperty("stage").GetString());
            Assert.Equal(JsonValueKind.Null, done.GetProperty("car").ValueKind);
        }
        finally
        {
            tracker.Fail();
        }

        Assert.Equal(HttpStatusCode.Gone, (await anon.GetAsync("/api/track?t=wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await anon.GetAsync("/api/track")).StatusCode);
    }

    // ---- pure helpers ----

    [Fact]
    public void Every_bot_text_has_all_translations_with_the_same_placeholders()
    {
        foreach (var key in BotTexts.Keys)
        {
            var holders = Regex.Matches(key, @"\{\d\}").Select(m => m.Value).Order().ToList();
            foreach (var lang in new[] { "sl", "de", "sr" })
            {
                var text = BotTexts.T(lang, key);
                Assert.False(string.IsNullOrWhiteSpace(text), $"{lang}: {key}");
                Assert.Equal(holders, Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Order().ToList());
            }
        }
    }

    [Theory]
    [InlineData("3, Trg republike, Center, Ljubljana, Upravna enota Ljubljana, 1000, Slovenija", "Trg republike 3, Ljubljana")]
    [InlineData("Letališče Jožeta Pučnika", "Letališče Jožeta Pučnika")]
    [InlineData("Slovenska cesta, Ljubljana", "Slovenska cesta, Ljubljana")]
    [InlineData("12a, Glavni trg, Kranj, Mestna občina Kranj, 4000, Slovenija", "Glavni trg 12a, Kranj")]
    public void Long_map_names_become_street_and_town(string name, string expected) =>
        Assert.Equal(expected, ChatBotEngine.Short(name));

    [Theory]
    [InlineData("en", "en")]
    [InlineData("de-AT", "de")]
    [InlineData("hr", "sr")]
    [InlineData("fr", null)]
    [InlineData(null, null)]
    public void Platform_language_codes_map_to_ours(string? code, string? expected) =>
        Assert.Equal(expected, ChatBotEngine.LanguageOf(code));

    [Fact]
    public void Distance_for_the_arrived_message()
    {
        var d = ChatRideWatcher.Meters(new GeoPoint(46.0569, 14.5058), new GeoPoint(46.0578, 14.5058));
        Assert.InRange(d, 95, 105);
    }
}
