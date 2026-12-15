using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Hubs;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Bots;
using TaxiDispatch.Api.Services.Geo;
using TaxiDispatch.Api.Services.Mail;
using TaxiDispatch.Api.Services.Units;

var builder = WebApplication.CreateBuilder(args);

// HTTPS only outside Development (redirect + HSTS + Secure cookie); Https:BehindProxy for TLS at a reverse proxy
builder.AddHttpsOnly();

// every connection carries the logged-in user for the audit triggers (drivers_audit, vehicles_audit, rides_audit…)
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<AuditUserInterceptor>();
builder.Services.AddDbContext<TaxiDbContext>((sp, o) => o
    .UseNpgsql(builder.Configuration.GetConnectionString("TaxiDb"))
    .UseSnakeCaseNamingConvention()
    .AddInterceptors(sp.GetRequiredService<AuditUserInterceptor>()));
// archived rides live in a separate database (taxi_history), see RideArchiver
builder.Services.AddDbContext<HistoryDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("TaxiHistoryDb"))
    .UseSnakeCaseNamingConvention());

builder.Services.AddSingleton<PhoneNormalizer>();
builder.Services.AddScoped<CallerInfoService>();
builder.Services.AddScoped<AuditLog>();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<IPasswordHasher<Driver>, PasswordHasher<Driver>>();
builder.Services.AddScoped<IPasswordHasher<MobileUser>, PasswordHasher<MobileUser>>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddScoped<RefreshTokens>();
builder.Services.AddHostedService<CallRetentionService>();
builder.Services.AddScoped<RideArchiver>();
builder.Services.AddHostedService<RideArchiveService>();
builder.Services.AddScoped<ShiftService>();
builder.Services.AddHostedService<ShiftTimeoutService>();
builder.Services.AddScoped<RideOfferService>();
builder.Services.AddHostedService<RideOfferTimeoutService>();

// --- Live push to the dispatcher screens (Hubs/DispatchHub.cs); the screens still poll slowly as a fallback ---
builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSingleton<DispatchNotifier>();

// --- Maps: self-hosted Nominatim (addresses) and OSRM (routes). Empty base URL = that service is off. ---
static void MapClient(HttpClient c, string? baseUrl)
{
    if (!string.IsNullOrWhiteSpace(baseUrl)) c.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(5);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("TaxiDispatch/1.0");
}
builder.Services.AddHttpClient<NominatimClient>(c => MapClient(c, builder.Configuration["Nominatim:BaseUrl"]));
builder.Services.AddHttpClient<OsrmClient>(c => MapClient(c, builder.Configuration["Osrm:BaseUrl"]));

// --- Car positions from the fleet system's feed (Units:FeedUrl, full URL; empty = off), see UnitPollingService ---
builder.Services.AddHttpClient<UnitFeedClient>(c =>
{
    var url = builder.Configuration["Units:FeedUrl"];
    if (!string.IsNullOrWhiteSpace(url)) c.BaseAddress = new Uri(url);
    c.Timeout = TimeSpan.FromSeconds(5);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("TaxiDispatch/1.0");
});
builder.Services.AddSingleton<UnitTracker>();
builder.Services.AddSingleton<MapAreas>();
builder.Services.AddSingleton<StandQueue>();
builder.Services.AddSingleton<ZoneQueue>();
builder.Services.AddSingleton<DemandMap>();
builder.Services.AddScoped<NearestUnitFinder>();
builder.Services.AddScoped<CarSuggester>();
builder.Services.AddScoped<RideEditor>();
builder.Services.AddScoped<TaxiDispatch.Api.Services.Invoicing.InvoiceService>();
builder.Services.AddScoped<DashboardStats>();
builder.Services.AddScoped<DocumentExpiry>();
builder.Services.AddScoped<CompanyStatements>();
builder.Services.AddHostedService<UnitPollingService>();

// --- Ride-end email to the company (Services/Mail): SMTP or SendGrid (Smtp:Host empty = off), route map on Map:TileUrl tiles ---
// the admin's mail server (System settings) wins over Smtp:*; its password is encrypted with keys kept in the database
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection(SmtpOptions.Section));
builder.Services.AddDataProtection().SetApplicationName("TaxiDispatch").PersistKeysToDbContext<TaxiDbContext>();
builder.Services.AddSingleton<MailSettingsStore>();
builder.Services.AddSingleton<ISmtpSender, SmtpSender>();
// or SendGrid's Web API (admin's choice in System settings); SendGrid:BaseUrl = the EU host for EU accounts
builder.Services.AddHttpClient(SmtpSender.SendGridClientName, c =>
{
    var baseUrl = builder.Configuration[$"{SendGridOptions.Section}:BaseUrl"];
    c.BaseAddress = new Uri((string.IsNullOrWhiteSpace(baseUrl) ? new SendGridOptions().BaseUrl : baseUrl).TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHttpClient<RouteMap>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(5);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("TaxiDispatch/1.0 (ride email map)"); // OSM tile policy: identify the app
});
builder.Services.AddScoped<RideEmailService>();
builder.Services.AddScoped<RideRatings>(); // rating links in the ride email + /rate page
builder.Services.AddScoped<RideCancel>();
builder.Services.AddScoped<RideSteps>(); // arrived / pickup / complete / no-show: dispatcher + driver app

// --- Chat bots: order a taxi from Telegram / WhatsApp / Viber (Services/Bots) ---
// no request logging: Telegram puts the bot token in the URL, which the HttpClient log would write out
builder.Services.AddHttpClient(TelegramChannel.ClientName, c => c.Timeout = TimeSpan.FromSeconds(40)).RemoveAllLoggers();
builder.Services.AddHttpClient(WhatsAppChannel.ClientName, c => c.Timeout = TimeSpan.FromSeconds(15)).RemoveAllLoggers();
builder.Services.AddHttpClient(ViberChannel.ClientName, c => c.Timeout = TimeSpan.FromSeconds(15)).RemoveAllLoggers();
builder.Services.AddSingleton<TelegramChannel>();
builder.Services.AddSingleton<WhatsAppChannel>();
builder.Services.AddSingleton<ViberChannel>();
builder.Services.AddSingleton<IChatChannel>(sp => sp.GetRequiredService<TelegramChannel>());
builder.Services.AddSingleton<IChatChannel>(sp => sp.GetRequiredService<WhatsAppChannel>());
builder.Services.AddSingleton<IChatChannel>(sp => sp.GetRequiredService<ViberChannel>());
builder.Services.AddScoped<ChatBotStore>();
builder.Services.AddScoped<ChatBotEngine>();
builder.Services.AddScoped<ChatRideWatcher>();
builder.Services.AddScoped<RideTracking>(); // "where is my car" page linked from the chat
builder.Services.AddHostedService<ChatRideWatcherService>();
builder.Services.AddHostedService<TelegramPoller>();
builder.Services.AddHostedService<RideEmailWorker>();

// --- Authentication: JWT for people (POST /api/auth/login), X-Api-Key for the phone system ---
var jwt = builder.Configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
if (!EF.IsDesignTime) jwt.Validate(); // dotnet ef (migrations) runs this file too and needs no key
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.Section));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false; // keep "sub" / "role" as they are in the token
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = jwt.SigningKey(),
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = Claims.Username,
            RoleClaimType = Claims.Role
        };
        o.Events = new JwtBearerEvents
        {
            // browsers can't send headers on a WebSocket: the hub gets the token as ?access_token=
            OnMessageReceived = ctx =>
            {
                if (ctx.HttpContext.Request.Path.StartsWithSegments("/api/hubs")
                    && ctx.Request.Query["access_token"] is { Count: > 0 } t)
                    ctx.Token = t;
                return Task.CompletedTask;
            },
            // a disabled user is locked out at once, not only when the token expires; so is a token whose role changed
            // (e.g. a partner made staff or the other way round must log in again)
            OnTokenValidated = async ctx =>
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<TaxiDbContext>();
                var role = ctx.Principal?.FindFirst(Claims.Role)?.Value;
                var hasId = int.TryParse(ctx.Principal?.FindFirst(Claims.UserId)?.Value, out var id);
                // driver tokens carry the driver id: a deactivated driver is out at once too
                var active = hasId && (role == Roles.Driver
                    ? await db.Drivers.AnyAsync(d => d.Id == id && d.Active)
                    : await db.Users.AnyAsync(u => u.Id == id && u.DisabledAt == null && u.Role.Name == role));
                if (!active) ctx.Fail("User is disabled or unknown");
            }
        };
    })
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null);

builder.Services.AddAuthorizationBuilder()
    // endpoints without an [Authorize]/[AllowAnonymous] attribute need a logged-in staff member
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireRole(Roles.Staff).Build())
    .AddPolicy(Policies.Staff, p => p.RequireRole(Roles.Staff))
    .AddPolicy(Policies.AnyUser, p => p.RequireRole(Roles.Everyone))
    .AddPolicy(Policies.Partner, p => p.RequireRole(Roles.Partners))
    .AddPolicy(Policies.Driver, p => p.RequireRole(Roles.Driver))
    .AddPolicy(Policies.InternalPartner, p => p.RequireRole(Roles.InternalPartner))
    .AddPolicy(Policies.ExternalPartner, p => p.RequireRole(Roles.ExternalPartner))
    .AddPolicy(Policies.Supervisor, p => p.RequireRole(Roles.Administrator, Roles.Supervisor))
    .AddPolicy(Policies.Admin, p => p.RequireRole(Roles.Administrator))
    .AddPolicy(Policies.PhoneSystem, p => p
        .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, ApiKeyAuthenticationHandler.SchemeName)
        .RequireRole([Roles.PhoneSystem, .. Roles.Staff]))
    .AddPolicy(Policies.PhoneSystemOnly, p => p
        .AddAuthenticationSchemes(ApiKeyAuthenticationHandler.SchemeName)
        .RequireRole(Roles.PhoneSystem));

// every error answer in the user's language (Accept-Language from the front end); controllers write English
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
{
    var lang = Languages.FromRequest(ctx.HttpContext);
    if (lang == Languages.Default) return;
    var p = ctx.ProblemDetails;
    p.Title = p.Title is null ? null : Messages.T(p.Title, lang);
    p.Detail = p.Detail is null ? null : Messages.T(p.Detail, lang);
    if (p is HttpValidationProblemDetails v)
        foreach (var key in v.Errors.Keys.ToList())
            v.Errors[key] = v.Errors[key].Select(e => Messages.T(e, lang)).ToArray();
});
builder.Services.AddExceptionHandler<DbConflictExceptionHandler>();
builder.Services.AddRouting(o => o.LowercaseUrls = true);
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
{
    // lets Swagger UI's "Authorize" button send the token / API key
    doc.Components ??= new OpenApiComponents();
    doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
    doc.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
        Description = "Token from POST /api/auth/login"
    };
    doc.Components.SecuritySchemes["ApiKey"] = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header, Name = ApiKeyAuthenticationHandler.Header,
        Description = "Phone system key (calls/incoming, calls/{id}/end)"
    };
    doc.Security =
    [
        new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] },
        new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("ApiKey", doc)] = [] }
    ];
    return Task.CompletedTask;
}));

var app = builder.Build();

// Docker / local dev: create or upgrade the database on startup.
// Production should apply migrations as a separate deployment step instead.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<TaxiDbContext>().Database.Migrate();
    scope.ServiceProvider.GetRequiredService<HistoryDbContext>().Database.Migrate(); // creates taxi_history if missing
}
{
    // installation data (zones, places, drivers... of one taxi company): Seed:Dataset = folder in SeedData/, empty = none
    using var scope = app.Services.CreateScope();
    SeedData.Apply(scope.ServiceProvider.GetRequiredService<TaxiDbContext>(), app.Configuration,
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SeedData"));
}

app.UseHttpsOnly();
app.UseExceptionHandler();
app.UseStatusCodePages(); // empty 401/403 from the auth middleware become problem+json

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    // interactive API page at /swagger; the root URL opens it
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "TaxiDispatch API"));
    app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription().AllowAnonymous();
}

// wwwroot (map page, dispatcher app) is served without login, before authorization; its data calls still need a token
app.UseStaticFiles();
app.MapGet("/map", () => Results.Redirect("/map.html")).ExcludeFromDescription().AllowAnonymous();
// customer's ride rating page (link in the ride-end email); the token stays in the query
app.MapGet("/rate", (HttpContext ctx) => Results.Redirect("/rate.html" + ctx.Request.QueryString)).ExcludeFromDescription().AllowAnonymous();
app.MapGet("/track", (HttpContext ctx) => Results.Redirect("/track.html" + ctx.Request.QueryString)).ExcludeFromDescription().AllowAnonymous();
// dispatcher screen: React app built from src/TaxiDispatch.Web into wwwroot/dispatch (see Dockerfile);
// /dispatch, /dispatch/ and any deep link get index.html (asset paths are absolute, /dispatch/assets/...)
app.MapFallbackToFile("/dispatch/{*path:nonfile}", "dispatch/index.html").AllowAnonymous();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<DispatchHub>(DispatchHub.Path);
app.MapHub<DriverHub>(DriverHub.Path);

app.Run();

/// <summary>Lets the test project start the API with WebApplicationFactory.</summary>
public partial class Program;
