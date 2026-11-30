using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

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
