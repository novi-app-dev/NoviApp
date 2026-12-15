using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Bots;
using TaxiDispatch.Api.Services.Mail;

namespace TaxiDispatch.Api.Tests;

/// <summary>
/// The API on an in-memory test server against a PostgreSQL 18 container (both databases in it).
/// Maps, the car feed and the daily background jobs are off. The first admin and a default tariff are created once.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string PbxKey = "test-pbx-key";
    private const string JwtKey = "test-only-jwt-signing-key-0123456789-abcdef";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:18").Build();

    /// <summary>Every mail the API sent in this test run.</summary>
    public FakeSmtp Smtp { get; } = new();

    /// <summary>Every request the chat bots sent to Telegram / WhatsApp / Viber in this test run.</summary>
    public FakeChat Chat { get; } = new();

    public string AdminToken { get; private set; } = "";
    public int TariffId { get; private set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(_db.GetConnectionString());
        cs.Database = "taxi_dispatch";
        var main = cs.ConnectionString;
        cs.Database = "taxi_history";
        var history = cs.ConnectionString;

        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:TaxiDb", main);
        builder.UseSetting("ConnectionStrings:TaxiHistoryDb", history);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("HeatMap:CacheSeconds", "0"); // HeatMapTests change orders / cars between two reads
        builder.UseSetting("Seed:Dataset", "test"); // made-up zones / stands (SeedData/test in this project), no real company's data
        builder.UseSetting("Jwt:Key", JwtKey);
        // the shared admin token must outlive the whole run (real default: 15 min, renewed by the refresh cookie)
        builder.UseSetting("Jwt:AccessMinutes", "600");
        builder.UseSetting("Pbx:ApiKey", PbxKey);
        builder.UseSetting("Https:Required", "false"); // the test server speaks plain http (HttpsTests turn it on)
        builder.UseSetting("Units:FeedUrl", "");
        builder.UseSetting("Units:AppPositions", "false"); // tests set car positions on the UnitTracker themselves
        builder.UseSetting("Shifts:TimeoutCheck", "false"); // ShiftTests call EndSilentAsync themselves
        builder.UseSetting("RideOffers:TimeoutCheck", "false"); // RideOfferTests call ExpireAsync themselves
        builder.UseSetting("Osrm:BaseUrl", "");
        builder.UseSetting("Nominatim:BaseUrl", "");
        builder.UseSetting("RideEmail:Worker", "false"); // RideEmailTests call SendDueAsync themselves
        builder.UseSetting("App:PublicUrl", "http://rate.test"); // rating links in the ride email
        builder.UseSetting("Map:TileUrl", "");           // ride email maps are drawn without tiles (no internet in tests)
        builder.UseSetting("Bots:TelegramPolling", "false"); // ChatBotTests post the updates to the webhook
        builder.UseSetting("Bots:Watcher", "false");         // ChatBotTests call ChatRideWatcher.RunAsync themselves
        builder.ConfigureTestServices(services =>
        {
            // mails go to the in-memory FakeSmtp instead of a mail server
            foreach (var d in services.Where(d => d.ServiceType == typeof(ISmtpSender)).ToList()) services.Remove(d);
            services.AddSingleton(Smtp);
            services.AddSingleton<ISmtpSender>(Smtp);

            // the chat platforms answer from memory
            foreach (var name in new[] { TelegramChannel.ClientName, WhatsAppChannel.ClientName, ViberChannel.ClientName })
                services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => Chat);

            // daily jobs would run at start and change data under the tests
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                         && (d.ImplementationType == typeof(CallRetentionService) || d.ImplementationType == typeof(RideArchiveService)))
                         .ToList())
                services.Remove(d);
        });
    }

    public async Task InitializeAsync()
    {
        // Program.cs reads the JWT key while building; the environment is the earliest place for it
        Environment.SetEnvironmentVariable("Jwt__Key", JwtKey);
        await _db.StartAsync();

        var anon = CreateClient();
        (await anon.PostAsJsonAsync("/api/users",
            new { username = "admin", fullName = "Admin", password = "test-password", roleId = 1 })).EnsureSuccessStatusCode();
        AdminToken = await LoginAsync("admin", "test-password");
        var admin = Client(AdminToken);
        var tariff = await admin.PostJsonAsync<IdDto>("/api/tariffs",
            new { name = "City", startFee = 2.5, priceKm = 1.2, waitTimeHour = 15, isDefault = true });
        TariffId = tariff.Id;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }

    public HttpClient Client(string? token = null)
    {
        var c = CreateClient();
        if (token is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    public HttpClient PhoneSystem()
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Add("X-Api-Key", PbxKey);
        return c;
    }

    public async Task<string> LoginAsync(string username, string password)
    {
        var res = await CreateClient().PostAsJsonAsync("/api/auth/login", new { username, password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    /// <summary>A new user (unique name) and their token. roleId 3 = dispatcher.</summary>
    public async Task<(int Id, string Token)> NewUserAsync(int roleId = 3, string? extension = null)
    {
        var name = "u" + Guid.NewGuid().ToString("N")[..10];
        var user = await Client(AdminToken).PostJsonAsync<IdDto>("/api/users",
            new { username = name, fullName = name, password = "test-password", roleId, extension });
        return (user.Id, await LoginAsync(name, "test-password"));
    }

    /// <summary>Live-update connection as this user (long polling over the test server).</summary>
    public async Task<HubConnection> HubAsync(string token, string path = "/api/hubs/dispatch")
    {
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(Server.BaseAddress, path), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
        await hub.StartAsync();
        return hub;
    }
}

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}

public record IdDto(int Id);
public record LongIdDto(long Id);

public static class HttpExtensions
{
    public static async Task<T> PostJsonAsync<T>(this HttpClient c, string url, object? body)
    {
        var res = await c.PostAsJsonAsync(url, body, ApiFactory.Json);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException($"POST {url}: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(ApiFactory.Json))!;
    }

    public static async Task<T> GetJsonAsync<T>(this HttpClient c, string url)
    {
        var res = await c.GetAsync(url);
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException($"GET {url}: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(ApiFactory.Json))!;
    }

    public static async Task Ok(this Task<HttpResponseMessage> request)
    {
        var res = await request;
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException($"{res.RequestMessage?.Method} {res.RequestMessage?.RequestUri}: {(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
    }
}
