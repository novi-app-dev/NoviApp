using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class MessageTests(ApiFactory api)
{
    private const string Password = "driver-pin-1";

    private async Task<(int Id, string Phone)> DriverWithPasswordAsync()
    {
        var phone = Data.Phone();
        var d = await api.Client(api.AdminToken).PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "Msg", surname = $"Driver{Data.Next()}", driverNumber = $"M{Data.Next()}", phone, password = Password,
        });
        return (d.Id, phone);
    }

    private async Task<string> DriverLoginAsync(string phone, string password = Password)
    {
        var res = await api.Client().PostAsJsonAsync("/api/driver/login", new { phone, password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    [Fact]
    public async Task Dispatcher_and_driver_exchange_messages()
    {
        var (driverId, phone) = await DriverWithPasswordAsync();
        var (_, dispatcherToken) = await api.NewUserAsync();
        var staff = api.Client(dispatcherToken);
        await using var hub = await api.HubAsync(dispatcherToken);
        var pushed = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<int, JsonElement>("messagesChanged", (id, m) =>
        {
            if (id == driverId && m.ValueKind == JsonValueKind.Object && m.GetProperty("direction").GetString() == "FromDriver")
                pushed.TrySetResult(m);
        });

        var sent = await staff.PostJsonAsync<JsonElement>($"/api/messages/driver/{driverId}", new { text = "  Call the dispatcher  " });
        Assert.Equal("Call the dispatcher", sent.GetProperty("text").GetString());
        Assert.Equal("ToDriver", sent.GetProperty("direction").GetString());

        var driver = api.Client(await DriverLoginAsync(phone));
        var inbox = await driver.GetJsonAsync<List<JsonElement>>("/api/driver/messages");
        var first = Assert.Single(inbox);
        Assert.Equal("Call the dispatcher", first.GetProperty("text").GetString());
        await driver.PostAsJsonAsync("/api/driver/messages/read", new { upToId = first.GetProperty("id").GetInt64() }).Ok();

        var reply = await driver.PostJsonAsync<JsonElement>("/api/driver/messages", new { text = "On my way" });
        Assert.Equal("FromDriver", reply.GetProperty("direction").GetString());
        var live = await pushed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("On my way", live.GetProperty("text").GetString());
        Assert.StartsWith("Msg ", live.GetProperty("driverName").GetString());

        var unread = await staff.GetJsonAsync<JsonElement>("/api/messages/unread");
        Assert.Contains(driverId, unread.GetProperty("driverIds").EnumerateArray().Select(x => x.GetInt32()));

        var thread = await staff.GetJsonAsync<JsonElement>($"/api/messages/driver/{driverId}");
        var messages = thread.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["Call the dispatcher", "On my way"], messages.Select(m => m.GetProperty("text").GetString()));
        Assert.NotEqual(JsonValueKind.Null, messages[0].GetProperty("readAt").ValueKind); // the driver read it

        await staff.PostAsync($"/api/messages/driver/{driverId}/read", null).Ok();
        unread = await staff.GetJsonAsync<JsonElement>("/api/messages/unread");
        Assert.DoesNotContain(driverId, unread.GetProperty("driverIds").EnumerateArray().Select(x => x.GetInt32()));

        var conversations = await staff.GetJsonAsync<List<JsonElement>>("/api/messages/conversations");
        var mine = conversations.Single(c => c.GetProperty("driver").GetProperty("id").GetInt32() == driverId);
        Assert.Equal("On my way", mine.GetProperty("last").GetProperty("text").GetString());
        Assert.Equal(0, mine.GetProperty("unread").GetInt32());
    }

    [Fact]
    public async Task Driver_tokens_only_open_the_driver_api()
    {
        var (_, phone) = await DriverWithPasswordAsync();
        var driver = api.Client(await DriverLoginAsync(phone));
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.GetAsync("/api/rides/open")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.GetAsync("/api/messages/conversations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client(api.AdminToken).GetAsync("/api/driver/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await driver.GetAsync("/api/driver/me")).StatusCode);
    }

    [Fact]
    public async Task Wrong_passwords_lock_the_driver_login()
    {
        var (_, phone) = await DriverWithPasswordAsync();
        var anon = api.Client();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await anon.PostAsJsonAsync("/api/driver/login", new { phone, password = "wrong-pin" })).StatusCode);
        var res = await anon.PostAsJsonAsync("/api/driver/login", new { phone, password = Password });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("locked", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Bad_texts_and_unknown_drivers_are_refused()
    {
        var staff = api.Client(api.AdminToken);
        var (driverId, _) = await DriverWithPasswordAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsJsonAsync($"/api/messages/driver/{driverId}", new { text = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await staff.PostAsJsonAsync($"/api/messages/driver/{driverId}", new { text = new string('x', 501) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsJsonAsync("/api/messages/driver/999999999", new { text = "Hi" })).StatusCode);
    }

    [Fact]
    public async Task A_message_to_all_drivers_reaches_every_active_driver()
    {
        var (driverId, phone) = await DriverWithPasswordAsync();
        var staff = api.Client(api.AdminToken);
        var before = await staff.GetJsonAsync<JsonElement>("/api/messages/broadcasts/recipients");

        var text = $"Road closed {Data.Next()}";
        var sent = await staff.PostJsonAsync<JsonElement>("/api/messages/broadcasts", new { text, audience = "All" });
        Assert.Equal("All", sent.GetProperty("audience").GetString());
        Assert.True(sent.GetProperty("recipients").GetInt32() >= before.GetProperty("all").GetInt32());

        var driver = api.Client(await DriverLoginAsync(phone));
        var copy = (await driver.GetJsonAsync<List<JsonElement>>("/api/driver/messages")).Single(m => m.GetProperty("text").GetString() == text);
        Assert.Equal(sent.GetProperty("id").GetInt64(), copy.GetProperty("broadcastId").GetInt64());
        await driver.PostAsJsonAsync("/api/driver/messages/read", new { upToId = copy.GetProperty("id").GetInt64() }).Ok();

        var listed = (await staff.GetJsonAsync<List<JsonElement>>("/api/messages/broadcasts"))
            .Single(b => b.GetProperty("id").GetInt64() == sent.GetProperty("id").GetInt64());
        Assert.Equal(1, listed.GetProperty("read").GetInt32());

        // copies don't put every driver on the conversation list
        var conversations = await staff.GetJsonAsync<List<JsonElement>>("/api/messages/conversations");
        Assert.DoesNotContain(conversations, c => c.GetProperty("driver").GetProperty("id").GetInt32() == driverId);
    }

    [Fact]
    public async Task Working_drivers_are_those_of_cars_online_in_the_feed()
    {
        var admin = api.Client(api.AdminToken);
        var online = await Data.VehicleAsync(admin);
        var offline = await Data.VehicleAsync(admin);
        var working = await admin.PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "Working", surname = $"Driver{Data.Next()}", phone = Data.Phone(), defaultVehicleId = online.Id,
        });
        var resting = await admin.PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "Resting", surname = $"Driver{Data.Next()}", phone = Data.Phone(), defaultVehicleId = offline.Id,
        });
        var numbers = await Task.WhenAll(new[] { online.Id, offline.Id }.Select(id => admin.GetJsonAsync<JsonElement>($"/api/vehicles/{id}")));
        string Number(int i) => numbers[i].GetProperty("vehicleNumber").GetString()!;

        var tracker = api.Services.GetRequiredService<UnitTracker>();
        try
        {
            tracker.Update([new UnitMarker(1, Number(0), 46.05, 14.5, 0, 0, 0, null), new UnitMarker(2, Number(1), 46.06, 14.5, 0, -1, 0, null)]);
            var recipients = await admin.GetJsonAsync<JsonElement>("/api/messages/broadcasts/recipients");
            Assert.True(recipients.GetProperty("feedOk").GetBoolean());
            Assert.Equal(1, recipients.GetProperty("working").GetInt32());

            var text = $"Working only {Data.Next()}";
            var sent = await admin.PostJsonAsync<JsonElement>("/api/messages/broadcasts", new { text, audience = "Working" });
            Assert.Equal(1, sent.GetProperty("recipients").GetInt32());
            var workingThread = await admin.GetJsonAsync<JsonElement>($"/api/messages/driver/{working.Id}");
            Assert.Contains(workingThread.GetProperty("messages").EnumerateArray(), m => m.GetProperty("text").GetString() == text);
            var restingThread = await admin.GetJsonAsync<JsonElement>($"/api/messages/driver/{resting.Id}");
            Assert.DoesNotContain(restingThread.GetProperty("messages").EnumerateArray(), m => m.GetProperty("text").GetString() == text);

            // feed down: who is working is not known
            tracker.Fail();
            recipients = await admin.GetJsonAsync<JsonElement>("/api/messages/broadcasts/recipients");
            Assert.Equal(JsonValueKind.Null, recipients.GetProperty("working").ValueKind);
            Assert.Equal(HttpStatusCode.Conflict,
                (await admin.PostAsJsonAsync("/api/messages/broadcasts", new { text = "Hi", audience = "Working" })).StatusCode);
            // the audience is required (never "everyone" by accident)
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/messages/broadcasts", new { text = "Hi" })).StatusCode);
        }
        finally
        {
            tracker.Update([]);
        }
    }

    [Fact]
    public async Task Predefined_messages_are_kept_per_audience()
    {
        var admin = api.Client(api.AdminToken);
        await admin.PutAsJsonAsync("/api/messages/canned/dispatcher", new { texts = new[] { "Call the dispatcher", " ", "Customer is waiting" } }).Ok();
        await admin.PutAsJsonAsync("/api/messages/canned/driver", new { texts = new[] { "On my way", "Customer not here" } }).Ok();

        var forDispatcher = await admin.GetJsonAsync<List<JsonElement>>("/api/messages/canned/dispatcher");
        Assert.Equal(["Call the dispatcher", "Customer is waiting"], forDispatcher.Select(c => c.GetProperty("text").GetString()));

        var (_, phone) = await DriverWithPasswordAsync();
        var forDriver = await api.Client(await DriverLoginAsync(phone)).GetJsonAsync<List<JsonElement>>("/api/driver/canned");
        Assert.Equal(["On my way", "Customer not here"], forDriver.Select(c => c.GetProperty("text").GetString()));

        var (_, dispatcherToken) = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.Client(dispatcherToken).PutAsJsonAsync("/api/messages/canned/driver", new { texts = new[] { "x" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/messages/canned/nobody")).StatusCode);
    }
}
