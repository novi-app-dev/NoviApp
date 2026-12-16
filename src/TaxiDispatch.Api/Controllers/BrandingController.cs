using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// The installation's look (user's choices): default colour theme + own logo, set by an admin; each user may pick their own
/// theme (PUT /api/auth/theme). Read anonymously: the login form, the customer pages and the driver app's login need it.
/// </summary>
public class BrandingController(TaxiDbContext db, IWebHostEnvironment env) : ApiControllerBase(db)
{
    /// <summary>Default theme, the themes on offer and whether an own logo is set (version = changes when it does).</summary>
    [AllowAnonymous]
    [HttpGet]
    public async Task<BrandingDto> Get()
    {
        var theme = await DefaultThemeAsync(Db);
        var name = await Db.AppSettings.Where(s => s.Key == AppSetting.AppName).Select(s => s.Value).FirstOrDefaultAsync();
        var logo = await Db.Branding.Where(b => b.Id == Branding.SingleId && (b.Logo != null || b.LogoDark != null))
            .Select(b => new { HasLogo = b.Logo != null, HasDark = b.LogoDark != null, b.UpdatedAt }).FirstOrDefaultAsync();
        return new(theme, Themes.Supported, logo?.HasLogo == true, logo?.UpdatedAt?.Ticks.ToString() ?? "default",
            string.IsNullOrWhiteSpace(name) ? DefaultName : name, logo?.HasDark == true);
    }

    /// <summary>
    /// The own logo, else the built-in default (wwwroot/logo.svg). <paramref name="dark"/> = for a dark background: the
    /// dark-background logo when one is uploaded, else the normal one.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("logo")]
    public async Task<IActionResult> Logo(bool dark = false)
    {
        Response.Headers.CacheControl = "public, no-cache";
        var own = await Db.Branding.Where(b => b.Id == Branding.SingleId)
            .Select(b => dark && b.LogoDark != null
                ? new { Logo = b.LogoDark, Type = b.LogoDarkType }
                : new { b.Logo, Type = b.LogoType }).FirstOrDefaultAsync();
        if (own?.Logo is not null) return File(own.Logo, own.Type!);
        var file = env.WebRootFileProvider.GetFileInfo("logo.svg");
        return file.Exists ? File(file.CreateReadStream(), "image/svg+xml") : NotFound();
    }

    /// <summary>The installation's name (headers, login, browser tab); empty = back to "TaxiDispatch".</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("name")]
    public async Task<IActionResult> SetName(AppNameRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var name = req.Name?.Trim() ?? "";
        if (name.Length > MaxNameLength) return ValidationProblem("The name may have at most 40 characters");
        var s = await Db.AppSettings.FindAsync(AppSetting.AppName);
        if (name.Length == 0 || name == DefaultName)
        {
            if (s is not null) { Db.AppSettings.Remove(s); await Db.SaveChangesAsync(); }
            return NoContent();
        }
        if (s is null) Db.AppSettings.Add(s = new AppSetting { Key = AppSetting.AppName });
        s.Value = name;
        s.UpdatedById = userId;
        s.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    public const string DefaultName = "TaxiDispatch";
    public const int MaxNameLength = 40;

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("theme")]
    public async Task<IActionResult> SetTheme(DefaultThemeRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!Themes.IsSupported(req.Theme)) return ValidationProblem("Theme must be light, dark, taxi or contrast");
        var s = await Db.AppSettings.FindAsync(AppSetting.DefaultTheme);
        if (s is null) Db.AppSettings.Add(s = new AppSetting { Key = AppSetting.DefaultTheme });
        s.Value = req.Theme;
        s.UpdatedById = userId;
        s.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Replaces the logo (multipart field "file"; PNG / JPEG / WebP, at most 500 KB). SVG is refused (scripts).</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("logo")]
    [RequestSizeLimit(Branding.MaxLogoBytes + 64 * 1024)]
    public Task<IActionResult> SetLogo(IFormFile file) => SaveLogoAsync(file, dark: false);

    /// <summary>The logo for dark backgrounds (dark theme, taxi theme headers); same rules as the logo.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("logo/dark")]
    [RequestSizeLimit(Branding.MaxLogoBytes + 64 * 1024)]
    public Task<IActionResult> SetDarkLogo(IFormFile file) => SaveLogoAsync(file, dark: true);

    private async Task<IActionResult> SaveLogoAsync(IFormFile file, bool dark)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (file.Length is 0 or > Branding.MaxLogoBytes) return BadLogo();
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        if (DriversController.PhotoType(bytes) is not string type) return BadLogo();
        var row = await Db.Branding.FindAsync(Branding.SingleId);
        if (row is null) Db.Branding.Add(row = new Branding());
        if (dark) { row.LogoDark = bytes; row.LogoDarkType = type; }
        else { row.Logo = bytes; row.LogoType = type; }
        row.UpdatedById = userId;
        row.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Back to the built-in default logo.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("logo")]
    public async Task<IActionResult> DeleteLogo()
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        await Db.Branding.Where(b => b.Id == Branding.SingleId).ExecuteUpdateAsync(s => s
            .SetProperty(b => b.Logo, (byte[]?)null).SetProperty(b => b.LogoType, (string?)null)
            .SetProperty(b => b.UpdatedById, userId).SetProperty(b => b.UpdatedAt, DateTime.UtcNow));
        return NoContent();
    }

    /// <summary>No own dark-background logo any more: dark backgrounds show the normal logo again.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("logo/dark")]
    public async Task<IActionResult> DeleteDarkLogo()
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        await Db.Branding.Where(b => b.Id == Branding.SingleId).ExecuteUpdateAsync(s => s
            .SetProperty(b => b.LogoDark, (byte[]?)null).SetProperty(b => b.LogoDarkType, (string?)null)
            .SetProperty(b => b.UpdatedById, userId).SetProperty(b => b.UpdatedAt, DateTime.UtcNow));
        return NoContent();
    }

    public static async Task<string> DefaultThemeAsync(TaxiDbContext db)
    {
        var v = await db.AppSettings.Where(s => s.Key == AppSetting.DefaultTheme).Select(s => s.Value).FirstOrDefaultAsync();
        return Themes.IsSupported(v) ? v! : Themes.Default;
    }

    private ObjectResult BadLogo() => Problem(statusCode: 400, title: "Logo must be a PNG, JPEG or WebP image of at most 500 KB");
}

/// <param name="LogoVersion">Changes whenever the logo does ("default" = the built-in one): add it to the logo URL.</param>
/// <param name="Name">The installation's name (admin Appearance, default "TaxiDispatch").</param>
/// <param name="HasDarkLogo">A logo for dark backgrounds is uploaded (GET logo?dark=true).</param>
public record BrandingDto(string DefaultTheme, string[] Themes, bool HasLogo, string LogoVersion, string Name, bool HasDarkLogo);

public record AppNameRequest(string? Name);

public record DefaultThemeRequest(string Theme);
