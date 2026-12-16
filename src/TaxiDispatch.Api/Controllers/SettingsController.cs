using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using Microsoft.Extensions.Options;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Mail;

namespace TaxiDispatch.Api.Controllers;

/// <summary>App-wide settings from the admin page. Read = Supervisor (document warning days: any staff), change = Admin.</summary>
public class SettingsController(TaxiDbContext db) : ApiControllerBase(db)
{
    /// <summary>Company's default share of ride prices (%), used for drivers without their own commission.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("commission")]
    public async Task<CommissionSetting> GetCommission() => new(await CommissionPercentAsync(Db));

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("commission")]
    public async Task<IActionResult> SetCommission(CommissionSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var s = await Db.AppSettings.FindAsync(AppSetting.CommissionPercent);
        if (s is null) Db.AppSettings.Add(s = new AppSetting { Key = AppSetting.CommissionPercent });
        s.Value = req.Percent.ToString(CultureInfo.InvariantCulture);
        s.UpdatedById = userId;
        s.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>How many days ahead the call center warns about driver / vehicle documents running out (default 30).</summary>
    [Authorize(Policy = Policies.Staff)]
    [HttpGet("documents")]
    public async Task<DocumentSetting> GetDocuments() => new(await DocumentExpiry.WarnDaysAsync(Db));

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("documents")]
    public async Task<IActionResult> SetDocuments(DocumentSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var s = await Db.AppSettings.FindAsync(AppSetting.DocumentWarnDays);
        if (s is null) Db.AppSettings.Add(s = new AppSetting { Key = AppSetting.DocumentWarnDays });
        s.Value = req.WarnDays.ToString(CultureInfo.InvariantCulture);
        s.UpdatedById = userId;
        s.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Minutes without a word from the driver app after which a running shift ends (default 30).</summary>
    [Authorize(Policy = Policies.Staff)]
    [HttpGet("shifts")]
    public async Task<ShiftSetting> GetShifts() => new(await ShiftService.TimeoutMinutesAsync(Db));

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("shifts")]
    public async Task<IActionResult> SetShifts(ShiftSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var s = await Db.AppSettings.FindAsync(AppSetting.ShiftTimeoutMinutes);
        if (s is null) Db.AppSettings.Add(s = new AppSetting { Key = AppSetting.ShiftTimeoutMinutes });
        s.Value = req.TimeoutMinutes.ToString(CultureInfo.InvariantCulture);
        s.UpdatedById = userId;
        s.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Driver app switches (admin "Driver app" page): show the stands / zones lists. Both default to on.</summary>
    [Authorize(Policy = Policies.Staff)]
    [HttpGet("driver-app")]
    public Task<DriverAppSetting> GetDriverApp() => DriverAppSettings.LoadAsync(Db);

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("driver-app")]
    public async Task<IActionResult> SetDriverApp(DriverAppSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        await SetAsync(AppSetting.DriverAppShowStands, req.ShowStands ? "true" : "false", userId);
        await SetAsync(AppSetting.DriverAppShowZones, req.ShowZones ? "true" : "false", userId);
        await SetAsync(AppSetting.DriverAppZoneFreeCars, req.ZoneFreeCars ? "true" : "false", userId);
        await SetAsync(AppSetting.DriverAppZoneBusyCars, req.ZoneBusyCars ? "true" : "false", userId);
        await SetAsync(AppSetting.DriverAppHeatMap, req.HeatMap ? "true" : "false", userId);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Call center switches (admin System settings, user's choice): show the stands / zones strips. Both default to on.</summary>
    [Authorize(Policy = Policies.Staff)]
    [HttpGet("call-center")]
    public Task<CallCenterSetting> GetCallCenter() => CallCenterSettings.LoadAsync(Db);

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("call-center")]
    public async Task<IActionResult> SetCallCenter(CallCenterSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        await SetAsync(AppSetting.CallCenterShowStands, req.ShowStands ? "true" : "false", userId);
        await SetAsync(AppSetting.CallCenterShowZones, req.ShowZones ? "true" : "false", userId);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Seconds a driver logged in to a car has to answer an offered ride before it goes back to Ordered (default 30, 0 = off).</summary>
    [Authorize(Policy = Policies.Staff)]
    [HttpGet("offers")]
    public async Task<OfferSetting> GetOffers() => new(await RideOfferService.TimeoutSecondsAsync(Db));

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("offers")]
    public async Task<IActionResult> SetOffers(OfferSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (req.TimeoutSeconds is > 0 and < 10) return ValidationProblem("Give 0 (no timeout) or 10 to 600 seconds.");
        await SetAsync(AppSetting.RideOfferTimeoutSeconds, req.TimeoutSeconds.ToString(CultureInfo.InvariantCulture), userId);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// Order form fields that Tab / Enter move through, in order; null = the built-in order (every field as laid out).
    /// Read by every dispatcher's order form.
    /// </summary>
    [Authorize(Policy = Policies.Staff)]
    [HttpGet("order-form")]
    public async Task<OrderFormSetting> GetOrderForm() =>
        new(await Db.AppSettings.Where(s => s.Key == AppSetting.OrderFormTabOrder).Select(s => s.Value).FirstOrDefaultAsync()
            is { Length: > 0 } v ? v.Split(',') : null);

    /// <summary>Fields = null or empty resets to the built-in order.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("order-form")]
    public async Task<IActionResult> SetOrderForm(OrderFormSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var fields = (req.TabOrder ?? []).Select(f => f.Trim()).Where(f => f.Length > 0).Distinct().ToList();
        if (fields.Any(f => f.Length > 30 || !f.All(char.IsAsciiLetterOrDigit)))
            return ValidationProblem("Field keys are short names made of letters and digits.");
        var value = string.Join(',', fields);
        if (value.Length > 200) return ValidationProblem("Too many fields.");

        var s = await Db.AppSettings.FindAsync(AppSetting.OrderFormTabOrder);
        if (fields.Count == 0)
        {
            if (s is not null) Db.AppSettings.Remove(s);
        }
        else
        {
            if (s is null) Db.AppSettings.Add(s = new AppSetting { Key = AppSetting.OrderFormTabOrder });
            s.Value = value;
            s.UpdatedById = userId;
            s.UpdatedAt = DateTime.UtcNow;
        }
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>"Send ahead" minutes for pre-booked rides: the choices in the order form and the preselected one.</summary>
    [Authorize(Policy = Policies.AnyUser)]
    [HttpGet("prebook")]
    public async Task<PrebookSetting> GetPrebook() =>
        new([.. await PrebookOptionsAsync(Db)], await PrebookDefaultAsync(Db));

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("prebook")]
    public async Task<IActionResult> SetPrebook(PrebookSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var options = (req.Options ?? []).Distinct().Order().ToList();
        if (options.Count is < 1 or > 10 || options.Any(m => m is < 1 or > 1440))
            return ValidationProblem("Give 1 to 10 choices between 1 and 1440 minutes.");
        if (!options.Contains(req.DefaultMinutes)) return ValidationProblem("The default must be one of the choices.");
        await SetAsync(AppSetting.PrebookAlertOptions, string.Join(',', options), userId);
        await SetAsync(AppSetting.PrebookAlertDefault, req.DefaultMinutes.ToString(CultureInfo.InvariantCulture), userId);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// Email the company / app user when the ride is completed (summary, route map, invoice PDF), and the language used
    /// when the order chose none (default Slovenian).
    /// </summary>
    [Authorize(Policy = Policies.Staff)]
    [HttpGet("ride-email")]
    public async Task<RideEmailSetting> GetRideEmail() => new(await RideEmailEnabledAsync(Db), await RideEmailLanguageAsync(Db));

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("ride-email")]
    public async Task<IActionResult> SetRideEmail(RideEmailSetting req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        await SetAsync(AppSetting.RideEmailEnabled, req.Enabled ? "true" : "false", userId);
        if (req.Language is { } lang)
        {
            if (!Languages.IsSupported(lang)) return Problem(statusCode: 400, title: "Language must be en, sl, de or sr");
            await SetAsync(AppSetting.RideEmailLanguage, lang, userId);
        }
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>The mail server for the ride emails (password never sent: hasPassword). Empty host = the server's own setting.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpGet("mail")]
    public async Task<MailServerSettingDto> GetMail([FromServices] MailSettingsStore store, CancellationToken ct)
    {
        var row = await Db.MailSetup.AsNoTracking().FirstOrDefaultAsync(ct) ?? new MailSettings();
        var current = await store.CurrentAsync(ct);
        var server = HttpContext.RequestServices.GetRequiredService<IOptions<SmtpOptions>>().Value;
        return new(row.Host, row.Port, row.Security, row.UserName, !string.IsNullOrEmpty(row.Password), row.FromAddress,
            current.Source, string.IsNullOrWhiteSpace(server.Host) ? null : server.Host,
            row.Provider, !string.IsNullOrEmpty(row.ApiKey));
    }

    /// <summary>
    /// Saves the mail service. Password / API key: null = unchanged, "" = removed, else the new one (stored encrypted).
    /// SendGrid needs a sender address (a verified sender in SendGrid).
    /// </summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("mail")]
    public async Task<IActionResult> SetMail(MailServerSettingRequest req, [FromServices] MailSettingsStore store, CancellationToken ct)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var row = await Db.MailSetup.FirstOrDefaultAsync(ct);
        if (row is null) Db.MailSetup.Add(row = new MailSettings());
        row.Host = Trim(req.Host);
        row.Port = req.Port;
        row.Security = req.Security;
        row.UserName = Trim(req.UserName);
        row.FromAddress = Trim(req.FromAddress);
        row.Provider = req.Provider;
        if (req.Password is not null) row.Password = req.Password.Length == 0 ? null : store.Protect(req.Password);
        if (req.ApiKey is not null) row.ApiKey = req.ApiKey.Trim().Length == 0 ? null : store.Protect(req.ApiKey.Trim());
        if (row.Provider == MailProvider.Smtp && row.Host is null && (row.UserName is not null || row.Password is not null))
            return Problem(statusCode: 400, title: "Enter the mail server");
        if (row.Provider == MailProvider.Sendgrid && row.FromAddress is null)
            return Problem(statusCode: 400, title: "Enter the sender address");
        await Db.SaveChangesAsync(ct);
        store.Invalidate();
        return NoContent();
    }

    /// <summary>Sends a short test email with the mail server in use; answers whether it went out and the server's error.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPost("mail/test")]
    public async Task<MailTestResult> TestMail(MailTestRequest req, [FromServices] ISmtpSender smtp, CancellationToken ct)
    {
        if (!await smtp.EnabledAsync(ct)) return new(false, Messages.T("Email sending is not set up on the server", Lang));
        var issuer = await Db.InvoiceSetup.AsNoTracking().Select(i => new { i.IssuerName, i.Email }).FirstOrDefaultAsync(ct);
        var text = Messages.T("This is a test email from the taxi dispatch system. The mail server works.", Lang);
        var mail = new OutgoingMail([req.To.Trim()], Messages.T("Test email", Lang),
            $"<p>{System.Net.WebUtility.HtmlEncode(text)}</p>", text, [], issuer?.IssuerName, issuer?.Email);
        try
        {
            await smtp.SendAsync(mail, ct);
            return new(true, null);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            return new(false, e.Message);
        }
    }

    private string Lang => Languages.FromRequest(HttpContext);

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private async Task SetAsync(string key, string value, int userId)
    {
        var s = await Db.AppSettings.FindAsync(key);
        if (s is null) Db.AppSettings.Add(s = new AppSetting { Key = key });
        s.Value = value;
        s.UpdatedById = userId;
        s.UpdatedAt = DateTime.UtcNow;
    }

    public static async Task<List<int>> PrebookOptionsAsync(TaxiDbContext db)
    {
        var v = await db.AppSettings.Where(s => s.Key == AppSetting.PrebookAlertOptions).Select(s => s.Value).FirstOrDefaultAsync();
        var list = (v ?? "").Split(',').Select(x => int.TryParse(x, out var m) ? m : 0).Where(m => m > 0).ToList();
        return list.Count > 0 ? list : [15, 30, 45, 60];
    }

    /// <summary>The preselected "send ahead" minutes (15 when not set).</summary>
    public static async Task<int> PrebookDefaultAsync(TaxiDbContext db) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.PrebookAlertDefault).Select(s => s.Value).FirstOrDefaultAsync()
            is { } v && int.TryParse(v, out var m) ? m : 15;

    /// <summary>Ride-end email on (the default when not set).</summary>
    public static async Task<bool> RideEmailEnabledAsync(TaxiDbContext db) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.RideEmailEnabled).Select(s => s.Value).FirstOrDefaultAsync() != "false";

    /// <summary>Ride email language when the order chose none (Slovenian unless set in System settings).</summary>
    public static async Task<string> RideEmailLanguageAsync(TaxiDbContext db, CancellationToken ct = default) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.RideEmailLanguage).Select(s => s.Value).FirstOrDefaultAsync(ct) is { } v
            && Languages.IsSupported(v) ? v : RideEmailService.DefaultLanguage;

    /// <summary>The global commission %, 0 when not set.</summary>
    public static async Task<decimal> CommissionPercentAsync(TaxiDbContext db) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.CommissionPercent).Select(s => s.Value).FirstOrDefaultAsync()
            is { } v && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : 0m;
}

public record CommissionSetting([Range(0, 100)] decimal Percent);

public record DocumentSetting([Range(0, 365)] int WarnDays);

public record ShiftSetting([Range(5, 1440)] int TimeoutMinutes);

/// <param name="TimeoutSeconds">0 = no timeout, else 10–600.</param>
public record OfferSetting([Range(0, 600)] int TimeoutSeconds);

/// <param name="TabOrder">Order form field keys (front end names: pickup, destination, note, company, submit…); null = built-in order.</param>
public record OrderFormSetting(string[]? TabOrder);

/// <param name="Options">Minutes offered in the order form, e.g. 15, 30, 45, 60.</param>
public record PrebookSetting(int[] Options, int DefaultMinutes);

/// <param name="Language">Mail language when the order chose none; null on PUT = unchanged.</param>
public record RideEmailSetting(bool Enabled, string? Language = null);

/// <param name="Source">"settings" = this mail server is used; "server" = the server's own setting (host empty here).</param>
/// <param name="ServerHost">The server's own mail server (used while Host is empty); null = none (sending off).</param>
/// <param name="Provider">Smtp = Host / Port / …; Sendgrid = SendGrid's Web API with the saved API key (hasApiKey).</param>
public record MailServerSettingDto(string? Host, int Port, MailSecurity Security, string? UserName, bool HasPassword,
    string? FromAddress, string Source, string? ServerHost, MailProvider Provider, bool HasApiKey);

public record MailServerSettingRequest(
    [MaxLength(200)] string? Host,
    [Range(1, 65535)] int Port,
    MailSecurity Security,
    [MaxLength(200)] string? UserName,
    [MaxLength(200)] string? Password,
    [MaxLength(200), EmailAddress] string? FromAddress,
    MailProvider Provider = MailProvider.Smtp,
    [MaxLength(200)] string? ApiKey = null);

public record MailTestRequest([Required, MaxLength(200), EmailAddress] string To);

public record MailTestResult(bool Ok, string? Error);

/// <param name="ZoneFreeCars">Zones list shows free cars in line (default on).</param>
/// <param name="ZoneBusyCars">Zones list also shows cars to / with a customer (default off).</param>
/// <param name="Theme">The installation's default colour theme (read only here: the driver app starts in it).</param>
public record DriverAppSetting(bool ShowStands, bool ShowZones, bool ZoneFreeCars = true, bool ZoneBusyCars = false, bool HeatMap = false,
    string Theme = Themes.Default);

/// <param name="ShowStands">Stands strip in the call center (default on).</param>
/// <param name="ShowZones">Zones strip in the call center (default on).</param>
public record CallCenterSetting(bool ShowStands = true, bool ShowZones = true);

public static class CallCenterSettings
{
    public static async Task<CallCenterSetting> LoadAsync(TaxiDbContext db)
    {
        var rows = await db.AppSettings
            .Where(s => s.Key == AppSetting.CallCenterShowStands || s.Key == AppSetting.CallCenterShowZones)
            .ToDictionaryAsync(s => s.Key, s => s.Value);
        return new(rows.GetValueOrDefault(AppSetting.CallCenterShowStands) != "false",
            rows.GetValueOrDefault(AppSetting.CallCenterShowZones) != "false");
    }
}

/// <summary>Reads the driver app switches (shared by the admin settings and the driver API).</summary>
public static class DriverAppSettings
{
    public static async Task<DriverAppSetting> LoadAsync(TaxiDbContext db)
    {
        var rows = await db.AppSettings
            .Where(s => s.Key == AppSetting.DriverAppShowStands || s.Key == AppSetting.DriverAppShowZones
                || s.Key == AppSetting.DriverAppZoneFreeCars || s.Key == AppSetting.DriverAppZoneBusyCars || s.Key == AppSetting.DriverAppHeatMap
                || s.Key == AppSetting.DefaultTheme)
            .ToDictionaryAsync(s => s.Key, s => s.Value);
        bool On(string key) => !rows.TryGetValue(key, out var v) || v != "false";
        return new(On(AppSetting.DriverAppShowStands), On(AppSetting.DriverAppShowZones), On(AppSetting.DriverAppZoneFreeCars),
            rows.GetValueOrDefault(AppSetting.DriverAppZoneBusyCars) == "true", rows.GetValueOrDefault(AppSetting.DriverAppHeatMap) == "true",
            Themes.IsSupported(rows.GetValueOrDefault(AppSetting.DefaultTheme)) ? rows[AppSetting.DefaultTheme] : Themes.Default);
    }
}
