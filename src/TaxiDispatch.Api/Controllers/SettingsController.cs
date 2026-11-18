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

    /// <summary>The global commission %, 0 when not set.</summary>
    public static async Task<decimal> CommissionPercentAsync(TaxiDbContext db) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.CommissionPercent).Select(s => s.Value).FirstOrDefaultAsync()
            is { } v && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : 0m;
}

public record CommissionSetting([Range(0, 100)] decimal Percent);

public record DocumentSetting([Range(0, 365)] int WarnDays);

/// <param name="TabOrder">Order form field keys (front end names: pickup, destination, note, company, submit…); null = built-in order.</param>
public record OrderFormSetting(string[]? TabOrder);
