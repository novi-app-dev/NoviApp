using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Controllers;

/// <summary>App-wide settings from the admin page. Read = Supervisor, change = Admin.</summary>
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

    /// <summary>The global commission %, 0 when not set.</summary>
    public static async Task<decimal> CommissionPercentAsync(TaxiDbContext db) =>
        await db.AppSettings.Where(s => s.Key == AppSetting.CommissionPercent).Select(s => s.Value).FirstOrDefaultAsync()
            is { } v && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : 0m;
}

public record CommissionSetting([Range(0, 100)] decimal Percent);
