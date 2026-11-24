using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Monthly ride statements for companies (completed rides with a company, live + archived). Supervisor.
/// month = "yyyy-MM" (local month), default the previous month.
/// </summary>
[Authorize(Policy = Policies.Supervisor)]
public class StatementsController(TaxiDbContext db, CompanyStatements statements) : ApiControllerBase(db)
{
    internal const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <param name="delayedOnly">only companies that pay at the end of the month</param>
    [HttpGet]
    public async Task<ActionResult<List<StatementSummary>>> Summary(string? month, bool delayedOnly = false, CancellationToken ct = default)
    {
        if (ParseMonth(month) is not (int y, int m)) return BadMonth();
        return await statements.SummaryAsync(y, m, delayedOnly, ct);
    }

    [HttpGet("{companyId:int}")]
    public async Task<ActionResult<Statement>> Company(int companyId, string? month, CancellationToken ct)
    {
        if (ParseMonth(month) is not (int y, int m)) return BadMonth();
        return await statements.CompanyAsync(companyId, y, m, ct) is { } s ? s : NotFound();
    }

    /// <summary>One company's statement as an Excel file.</summary>
    [HttpGet("{companyId:int}/xlsx")]
    public async Task<IActionResult> CompanyExcel(int companyId, string? month, CancellationToken ct)
    {
        if (ParseMonth(month) is not (int y, int m)) return BadMonth();
        if (await statements.CompanyAsync(companyId, y, m, ct) is not { } s) return NotFound();
        return File(CompanyStatements.Excel(s, Languages.FromRequest(HttpContext)), XlsxType, $"statement-{FileName(s.Company.Name)}-{y}-{m:00}.xlsx");
    }

    /// <summary>All companies of the month in one Excel file: a summary sheet and one sheet per company.</summary>
    [HttpGet("xlsx")]
    public async Task<IActionResult> AllExcel(string? month, bool delayedOnly = false, CancellationToken ct = default)
    {
        if (ParseMonth(month) is not (int y, int m)) return BadMonth();
        var summary = await statements.SummaryAsync(y, m, delayedOnly, ct);
        var list = await statements.CompaniesAsync(y, m, summary, ct);
        return File(CompanyStatements.Excel(y, m, summary, list, Languages.FromRequest(HttpContext)), XlsxType, $"statements-{y}-{m:00}.xlsx");
    }

    internal static (int Year, int Month)? ParseMonth(string? month)
    {
        if (string.IsNullOrWhiteSpace(month))
        {
            var prev = DateTime.Now.AddMonths(-1);
            return (prev.Year, prev.Month);
        }
        return DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            && d.Year is >= 2000 and <= 2100 ? (d.Year, d.Month) : null;
    }

    private ObjectResult BadMonth() => Problem(statusCode: 400, title: "month must be yyyy-MM");

    internal static string FileName(string name) =>
        new string(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-') is { Length: > 0 } s ? s : "company";
}
