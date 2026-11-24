using ClosedXML.Excel;
using TaxiDispatch.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Monthly ride statements per company: completed rides ordered for a company, by local ride time
/// (pickup time, else order time), from the main database and the archive together. Amount = final price.
/// Not invoices: the accounting program issues those; this is the list of rides to bill and to attach.
/// </summary>
public class CompanyStatements(TaxiDbContext db, HistoryDbContext history, IConfiguration config)
{
    private string TimeZone => config["Stats:TimeZone"] is { Length: > 0 } tz ? tz : "Europe/Ljubljana";

    /// <summary>Every company with completed rides in the month, with ride count and total.</summary>
    public async Task<List<StatementSummary>> SummaryAsync(int year, int month, bool delayedOnly, CancellationToken ct)
    {
        var lines = await LinesAsync(year, month, null, ct);
        var companyIds = lines.Select(l => l.CompanyId).Distinct().ToList();
        var companies = await db.Companies.AsNoTracking().Where(c => companyIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name, c.DelayedPayment }).ToDictionaryAsync(c => c.Id, ct);
        return lines.GroupBy(l => l.CompanyId)
            .Select(g =>
            {
                companies.TryGetValue(g.Key, out var c);
                return new StatementSummary(g.Key, c?.Name ?? g.First().CompanyName, c?.DelayedPayment ?? false,
                    g.Count(), g.Sum(l => l.Price ?? 0), g.Count(l => l.Price is null));
            })
            .Where(s => !delayedOnly || s.DelayedPayment)
            .OrderBy(s => s.CompanyName)
            .ToList();
    }

    /// <summary>One company's statement; null when the company doesn't exist.</summary>
    public async Task<Statement?> CompanyAsync(int companyId, int year, int month, CancellationToken ct)
    {
        var company = await db.Companies.AsNoTracking().Where(c => c.Id == companyId)
            .Select(CompanyProjection).FirstOrDefaultAsync(ct);
        if (company is null) return null;
        var lines = await LinesAsync(year, month, companyId, ct);
        return new Statement(company, year, month, lines, lines.Sum(l => l.Price ?? 0));
    }

    /// <summary>
    /// Statements of every company in the summary (for the all-companies Excel): the same few queries however many
    /// companies there are, not a round per company.
    /// </summary>
    public async Task<List<Statement>> CompaniesAsync(int year, int month, List<StatementSummary> summary, CancellationToken ct)
    {
        var ids = summary.Select(s => s.CompanyId).ToList();
        var companies = await db.Companies.AsNoTracking().Where(c => ids.Contains(c.Id))
            .Select(CompanyProjection).ToDictionaryAsync(c => c.Id, ct);
        var lines = (await LinesAsync(year, month, null, ct)).ToLookup(l => l.CompanyId);
        return summary
            .Select(s =>
            {
                var company = companies.GetValueOrDefault(s.CompanyId)
                    ?? new StatementCompany(s.CompanyId, s.CompanyName, null, null, null, s.DelayedPayment, null);
                var own = lines[s.CompanyId].ToList();
                return new Statement(company, year, month, own, own.Sum(l => l.Price ?? 0));
            })
            .ToList();
    }

    private static readonly System.Linq.Expressions.Expression<Func<Company, StatementCompany>> CompanyProjection =
        c => new StatementCompany(c.Id, c.Name, c.Address, c.Email, c.Phone, c.DelayedPayment, c.DiscountPercent);

    /// <summary>
    /// One company's months (newest first) from <paramref name="monthsBack"/> months ago up to the current month, with
    /// ride count and total; months without completed rides are left out. One query per database for the whole range.
    /// </summary>
    public async Task<List<StatementMonth>> MonthsAsync(int companyId, int monthsBack, CancellationToken ct)
    {
        var now = ToLocal(DateTime.UtcNow);
        var current = new DateOnly(now.Year, now.Month, 1);
        var lines = await LinesAsync(current.AddMonths(-monthsBack), current.AddMonths(1), companyId, ct);
        return lines.GroupBy(l => (l.RideAt.Year, l.RideAt.Month))
            .Select(g => new StatementMonth(g.Key.Year, g.Key.Month, g.Count(), g.Sum(l => l.Price ?? 0), g.Count(l => l.Price is null),
                g.Key.Year == current.Year && g.Key.Month == current.Month))
            .OrderByDescending(m => m.Year).ThenByDescending(m => m.Month)
            .ToList();
    }

    /// <summary>Completed company rides of the month, oldest first.</summary>
    public Task<List<StatementLine>> LinesAsync(int year, int month, int? companyId, CancellationToken ct)
    {
        var first = new DateOnly(year, month, 1);
        return LinesAsync(first, first.AddMonths(1), companyId, ct);
    }

    /// <summary>Completed company rides between two local days (to exclusive), oldest first.</summary>
    private async Task<List<StatementLine>> LinesAsync(DateOnly fromDay, DateOnly toDay, int? companyId, CancellationToken ct)
    {
        var (from, to) = (ToUtc(fromDay), ToUtc(toDay));

        var live = await db.Rides.AsNoTracking()
            .Where(r => r.Status == RideStatus.Completed && r.CompanyId != null
                && (companyId == null || r.CompanyId == companyId)
                && (r.PickupAt ?? r.CreatedAt) >= from && (r.PickupAt ?? r.CreatedAt) < to)
            .Select(r => new StatementLine(r.Id, r.PickupAt ?? r.CreatedAt, r.CompanyId!.Value, r.Company!.Name,
                r.Client != null ? r.Client.Name : null, r.PassengerName, r.PickupAddress, r.DestinationAddress,
                r.Driver != null ? r.Driver.Name + " " + r.Driver.Surname : null, r.Vehicle != null ? r.Vehicle.Registration : null,
                r.PaymentType != null ? r.PaymentType.Name : null, r.FinalDistanceKm ?? r.RouteDistanceKm, r.WaitMinutes,
                r.DiscountPercent, r.FinalPrice, r.SignatureRequired, r.Note, false))
            .ToListAsync(ct);

        var archived = await history.Rides.AsNoTracking()
            .Where(r => r.RideAt >= from && r.RideAt < to && r.Status == RideStatus.Completed && r.CompanyId != null
                && (companyId == null || r.CompanyId == companyId))
            .Select(r => new StatementLine(r.Id, r.RideAt, r.CompanyId!.Value, r.CompanyName ?? "",
                r.ClientName, r.PassengerName, r.PickupAddress, r.DestinationAddress, r.DriverName, r.VehicleRegistration,
                r.PaymentTypeName, r.FinalDistanceKm ?? r.RouteDistanceKm, r.WaitMinutes,
                r.DiscountPercent, r.FinalPrice, r.SignatureRequired, r.Note, true))
            .ToListAsync(ct);

        // a ride being archived right now could be in both for a moment
        var liveIds = live.Select(l => l.RideId).ToHashSet();
        return live.Concat(archived.Where(a => !liveIds.Contains(a.RideId)))
            .Select(l => l with { RideAt = ToLocal(l.RideAt) })
            .OrderBy(l => l.RideAt).ThenBy(l => l.RideId)
            .ToList();
    }

    // ---- Excel ----

    public static byte[] Excel(Statement s, string lang = Languages.Default)
    {
        using var wb = new XLWorkbook();
        AddSheet(wb, s, SheetName(s.Company.Name, []), lang);
        return Save(wb);
    }

    /// <summary>Summary sheet plus one sheet per company.</summary>
    public static byte[] Excel(int year, int month, List<StatementSummary> summary, List<Statement> statements,
        string lang = Languages.Default)
    {
        using var wb = new XLWorkbook();
        string T(string text) => Messages.T(text, lang);
        var summaryName = T("Summary");
        var ws = wb.AddWorksheet(summaryName);
        ws.Cell(1, 1).Value = Messages.T("Company ride statements {0}", lang, $"{month:00}/{year}");
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        string[] head = [T("Company"), T("Pays monthly"), T("Rides"), T("Without price"), T("Total €")];
        for (var i = 0; i < head.Length; i++) ws.Cell(3, i + 1).Value = head[i];
        var row = 4;
        foreach (var x in summary)
        {
            ws.Cell(row, 1).Value = x.CompanyName;
            ws.Cell(row, 2).Value = x.DelayedPayment ? T("Yes") : "";
            ws.Cell(row, 3).Value = x.Rides;
            ws.Cell(row, 4).Value = x.WithoutPrice;
            ws.Cell(row, 5).Value = x.Total;
            row++;
        }
        ws.Cell(row, 1).Value = T("Total");
        ws.Cell(row, 3).FormulaA1 = $"SUM(C4:C{row - 1})";
        ws.Cell(row, 5).FormulaA1 = $"SUM(E4:E{row - 1})";
        ws.Row(row).Style.Font.Bold = true;
        StyleTable(ws, 3, row, head.Length, moneyColumn: 5);

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { summaryName };
        foreach (var s in statements) AddSheet(wb, s, SheetName(s.Company.Name, used), lang);
        return Save(wb);
    }

    private static void AddSheet(XLWorkbook wb, Statement s, string name, string lang)
    {
        string T(string text) => Messages.T(text, lang);
        var ws = wb.AddWorksheet(name);
        ws.Cell(1, 1).Value = s.Company.Name;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = Messages.T("Rides {0}", lang, $"{s.Month:00}/{s.Year}");
        if (s.Company.Address is { } address) ws.Cell(3, 1).Value = address;

        string[] head = [T("Date"), T("Time"), T("Ride"), T("Client / passenger"), T("From"), T("To"), T("Driver"), T("Vehicle"),
            T("Payment"), T("Km"), T("Waiting min"), T("Discount %"), T("Signature"), T("Price €"), T("Note")];
        const int top = 5;
        for (var i = 0; i < head.Length; i++) ws.Cell(top, i + 1).Value = head[i];
        var row = top + 1;
        foreach (var l in s.Lines)
        {
            ws.Cell(row, 1).Value = l.RideAt.Date;
            ws.Cell(row, 1).Style.DateFormat.Format = "dd.mm.yyyy";
            ws.Cell(row, 2).Value = l.RideAt.ToString("HH:mm");
            ws.Cell(row, 3).Value = l.RideId;
            ws.Cell(row, 4).Value = string.Join(" / ", new[] { l.ClientName, l.PassengerName }.Where(x => !string.IsNullOrEmpty(x)).Distinct());
            ws.Cell(row, 5).Value = l.PickupAddress;
            ws.Cell(row, 6).Value = l.DestinationAddress ?? "";
            ws.Cell(row, 7).Value = l.DriverName ?? "";
            ws.Cell(row, 8).Value = l.Vehicle ?? "";
            ws.Cell(row, 9).Value = l.PaymentType ?? "";
            if (l.DistanceKm is { } km) ws.Cell(row, 10).Value = km;
            if (l.WaitMinutes is { } wait) ws.Cell(row, 11).Value = wait;
            if (l.DiscountPercent is { } disc and > 0) ws.Cell(row, 12).Value = disc;
            ws.Cell(row, 13).Value = l.SignatureRequired ? T("Yes") : "";
            if (l.Price is { } price) ws.Cell(row, 14).Value = price;
            ws.Cell(row, 15).Value = l.Note ?? "";
            row++;
        }
        ws.Cell(row, 1).Value = T("Total");
        ws.Cell(row, 3).Value = s.Lines.Count;
        ws.Cell(row, 14).FormulaA1 = s.Lines.Count == 0 ? "0" : $"SUM(N{top + 1}:N{row - 1})";
        ws.Row(row).Style.Font.Bold = true;
        StyleTable(ws, top, row, head.Length, moneyColumn: 14);
        ws.Column(10).Style.NumberFormat.Format = "0.0";
        ws.Column(5).Width = Math.Min(ws.Column(5).Width, 45);
        ws.Column(6).Width = Math.Min(ws.Column(6).Width, 45);
        ws.Column(15).Width = Math.Min(ws.Column(15).Width, 40);
    }

    private static void StyleTable(IXLWorksheet ws, int headRow, int totalRow, int columns, int moneyColumn)
    {
        var head = ws.Range(headRow, 1, headRow, columns);
        head.Style.Font.Bold = true;
        head.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8ECF2");
        head.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        ws.Range(totalRow, 1, totalRow, columns).Style.Border.TopBorder = XLBorderStyleValues.Thin;
        ws.Column(moneyColumn).Style.NumberFormat.Format = "#,##0.00";
        ws.SheetView.FreezeRows(headRow);
        ws.Columns(1, columns).AdjustToContents(headRow, totalRow);
    }

    private static byte[] Save(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Excel sheet names: at most 31 characters, no []:*?/\, unique.</summary>
    private static string SheetName(string name, HashSet<string> used)
    {
        var clean = new string(name.Select(ch => "[]:*?/\\".Contains(ch) ? ' ' : ch).ToArray()).Trim();
        if (clean.Length == 0) clean = "Company";
        if (clean.Length > 31) clean = clean[..31];
        var result = clean;
        for (var i = 2; !used.Add(result); i++)
        {
            var suffix = $" ({i})";
            result = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }
        return result;
    }

    private DateTime ToUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var tz)
            ? TimeZoneInfo.ConvertTimeToUtc(local, tz)
            : DateTime.SpecifyKind(local, DateTimeKind.Utc);
    }

    private DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var tz)
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz)
            : utc;
}

/// <param name="WithoutPrice">Completed rides with no final price (check before billing).</param>
public record StatementSummary(int CompanyId, string CompanyName, bool DelayedPayment, int Rides, decimal Total, int WithoutPrice);

/// <param name="Current">The month still running (not final yet).</param>
public record StatementMonth(int Year, int Month, int Rides, decimal Total, int WithoutPrice, bool Current);

public record StatementCompany(int Id, string Name, string? Address, string? Email, string? Phone, bool DelayedPayment,
    decimal? DiscountPercent);

public record Statement(StatementCompany Company, int Year, int Month, List<StatementLine> Lines, decimal Total);

/// <param name="RideAt">Local time of the ride (pickup time, else order time).</param>
/// <param name="DistanceKm">Final km, else the route km.</param>
/// <param name="Archived">From the history database.</param>
public record StatementLine(long RideId, DateTime RideAt, int CompanyId, string CompanyName, string? ClientName,
    string? PassengerName, string PickupAddress, string? DestinationAddress, string? DriverName, string? Vehicle,
    string? PaymentType, decimal? DistanceKm, int? WaitMinutes, decimal? DiscountPercent, decimal? Price,
    bool SignatureRequired, string? Note, bool Archived);
