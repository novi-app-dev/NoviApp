using Microsoft.AspNetCore.HttpOverrides;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>Section "Https" in the configuration.</summary>
public class HttpsOptions
{
    /// <summary>Plain HTTP is redirected to HTTPS, HSTS is sent and the refresh cookie is always Secure.
    /// Not set = on everywhere except the Development environment (Docker dev / local run).</summary>
    public bool? Required { get; set; }

    /// <summary>HTTPS port the redirect points to (the public port, e.g. the reverse proxy's).</summary>
    public int Port { get; set; } = 443;

    /// <summary>TLS ends at a reverse proxy (nginx, Caddy, IIS…) that forwards plain HTTP: trust its X-Forwarded-Proto /
    /// X-Forwarded-For so the API sees the original scheme and client IP. Only turn on when the API is reachable through
    /// the proxy alone.</summary>
    public bool BehindProxy { get; set; }

    /// <summary>How long browsers remember to use HTTPS only (Strict-Transport-Security max-age).</summary>
    public int HstsDays { get; set; } = 365;
}

/// <summary>HTTPS-only in production (open item 1): redirect, HSTS, forwarded headers from a reverse proxy.</summary>
public static class HttpsOnly
{
    public static HttpsOptions Read(IConfiguration config) => config.GetSection("Https").Get<HttpsOptions>() ?? new();

    public static bool IsRequired(HttpsOptions o, IHostEnvironment env) => o.Required ?? !env.IsDevelopment();

    public static void AddHttpsOnly(this WebApplicationBuilder builder)
    {
        var o = Read(builder.Configuration);
        var required = IsRequired(o, builder.Environment);
        builder.Services.Configure<HttpsOptions>(builder.Configuration.GetSection("Https"));
        builder.Services.PostConfigure<HttpsOptions>(x => x.Required = required);
        if (o.BehindProxy)
            builder.Services.Configure<ForwardedHeadersOptions>(f =>
            {
                f.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                // the proxy's address is not known in advance (Docker network); see BehindProxy
                f.KnownIPNetworks.Clear();
                f.KnownProxies.Clear();
            });
        if (!required) return;
        builder.Services.AddHttpsRedirection(r =>
        {
            r.HttpsPort = o.Port;
            r.RedirectStatusCode = StatusCodes.Status308PermanentRedirect; // keeps POST + body (API calls)
        });
        builder.Services.AddHsts(h => h.MaxAge = TimeSpan.FromDays(o.HstsDays));
    }

    /// <summary>First in the pipeline, so every later middleware sees the original scheme.</summary>
    public static void UseHttpsOnly(this WebApplication app)
    {
        var o = Read(app.Configuration);
        if (o.BehindProxy) app.UseForwardedHeaders();
        if (!IsRequired(o, app.Environment)) return;
        app.UseHsts(); // not sent for localhost (ASP.NET default)
        app.UseHttpsRedirection();
    }
}
