using System.Globalization;
using System.Linq.Expressions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Entities.History;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Invoicing;

namespace TaxiDispatch.Api.Services.Reports;

/// <summary>One ride in the rides list export, from the main or the history database.</summary>
public record RideReportRow(long Id, DateTime At, RideStatus Status, string? Customer, string Pickup, string? Destination,
    string? Driver, string? Vehicle, string? PaymentType, decimal? FullPrice, decimal? DiscountAmount, decimal? FinalPrice,
    decimal? VatPercent, decimal? VatAmount, decimal? NetPrice, decimal? CommissionPercent, decimal? CommissionAmount,
    bool? MonthlyPayment)
{
    public static readonly Expression<Func<Ride, RideReportRow>> FromRide = r => new RideReportRow(
        r.Id, r.PickupAt ?? r.CreatedAt, r.Status,
        r.Client != null ? r.Client.Name : r.Company != null ? r.Company.Name : r.PassengerName,
        r.PickupAddress, r.DestinationAddress,
        r.Driver == null ? null : r.Driver.Name + " " + r.Driver.Surname, r.Vehicle!.Registration, r.PaymentType!.Name,
        r.FullPrice, r.DiscountAmount, r.FinalPrice, r.VatPercent, r.VatAmount, r.NetPrice,
        r.CommissionPercent, r.CommissionAmount, r.DriverMonthlyPayment);

    public static readonly Expression<Func<RideHistory, RideReportRow>> FromHistory = r => new RideReportRow(
        r.Id, r.RideAt, r.Status, r.ClientName ?? r.CompanyName ?? r.PassengerName,
        r.PickupAddress, r.DestinationAddress, r.DriverName, r.VehicleRegistration, r.PaymentTypeName,
        r.FullPrice, r.DiscountAmount, r.FinalPrice, r.VatPercent, r.VatAmount, r.NetPrice,
        r.CommissionPercent, r.CommissionAmount, r.DriverMonthlyPayment);
}

/// <summary>
/// Sums over the completed rides of a list (deleted ones left out, like the dashboard). Rides completed before the
/// breakdown existed count their final price as full price; VAT / net only where saved. Commission null = not shown.
/// </summary>
public record RideReportTotals(int Rides, int Completed, decimal FullPrice, decimal Discount, decimal Paid, decimal Vat,
    decimal Net, decimal? Commission);

/// <summary>Totals, Excel and PDF of a filtered rides list (Ride search, archive, partner portal).</summary>
public static class RideReport
{
    /// <summary>Exports are refused above this (narrow the filters).</summary>
    public const int MaxRows = 20000;

    private record Sums(int Completed, decimal Full, decimal Discount, decimal Paid, decimal Vat, decimal Net, decimal Commission);

    public static async Task<RideReportTotals> TotalsAsync(IQueryable<Ride>? main, IQueryable<RideHistory>? arch,
        bool withCommission, CancellationToken ct = default)
    {
        var count = 0;
        var parts = new List<Sums>();
        if (main is not null)
        {
            count += await main.CountAsync(ct);
            parts.Add(await main.Where(r => r.Status == RideStatus.Completed && r.FinalPrice != null)
                .GroupBy(_ => 1)
                .Select(g => new Sums(g.Count(), g.Sum(r => r.FullPrice ?? r.FinalPrice!.Value), g.Sum(r => r.DiscountAmount ?? 0),
                    g.Sum(r => r.FinalPrice!.Value), g.Sum(r => r.VatAmount ?? 0), g.Sum(r => r.NetPrice ?? 0),
                    g.Sum(r => r.CommissionAmount ?? Math.Round(r.FinalPrice!.Value * (r.CommissionPercent ?? 0) / 100, 2))))
                .FirstOrDefaultAsync(ct) ?? new Sums(0, 0, 0, 0, 0, 0, 0));
        }
        if (arch is not null)
        {
            count += await arch.CountAsync(ct);
            parts.Add(await arch.Where(r => r.Status == RideStatus.Completed && r.FinalPrice != null)
                .GroupBy(_ => 1)
                .Select(g => new Sums(g.Count(), g.Sum(r => r.FullPrice ?? r.FinalPrice!.Value), g.Sum(r => r.DiscountAmount ?? 0),
                    g.Sum(r => r.FinalPrice!.Value), g.Sum(r => r.VatAmount ?? 0), g.Sum(r => r.NetPrice ?? 0),
                    g.Sum(r => r.CommissionAmount ?? Math.Round(r.FinalPrice!.Value * (r.CommissionPercent ?? 0) / 100, 2))))
                .FirstOrDefaultAsync(ct) ?? new Sums(0, 0, 0, 0, 0, 0, 0));
        }
        return new RideReportTotals(count, parts.Sum(p => p.Completed), parts.Sum(p => p.Full), parts.Sum(p => p.Discount),
            parts.Sum(p => p.Paid), parts.Sum(p => p.Vat), parts.Sum(p => p.Net),
            withCommission ? parts.Sum(p => p.Commission) : null);
    }

    /// <summary>All rows of the list, newest first; null when there are more than <see cref="MaxRows"/>.</summary>
    public static async Task<List<RideReportRow>?> RowsAsync(IQueryable<Ride>? main, IQueryable<RideHistory>? arch,
        CancellationToken ct = default)
    {
        var rows = new List<RideReportRow>();
        if (main is not null)
            rows.AddRange(await main.OrderByDescending(r => r.PickupAt ?? r.CreatedAt).ThenByDescending(r => r.Id)
                .Take(MaxRows + 1).Select(RideReportRow.FromRide).ToListAsync(ct));
        if (arch is not null)
            rows.AddRange(await arch.OrderByDescending(r => r.RideAt).ThenByDescending(r => r.Id)
                .Take(MaxRows + 1).Select(RideReportRow.FromHistory).ToListAsync(ct));
        if (rows.Count > MaxRows) return null;
        return [.. rows.OrderByDescending(r => r.At).ThenByDescending(r => r.Id)];
    }

    /// <summary>UTC → local time of Stats:TimeZone (default Europe/Ljubljana).</summary>
    public static Func<DateTime, DateTime> LocalTime(IConfiguration config)
    {
        var id = config["Stats:TimeZone"] is { Length: > 0 } tz ? tz : "Europe/Ljubljana";
        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)
            ? utc => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)
            : utc => utc;
    }

    /// <summary>"01.11.2026 – 30.11.2026" for a from / to (exclusive) range in UTC.</summary>
    public static string Period(DateTime? from, DateTime? to, Func<DateTime, DateTime> toLocal) =>
        $"{(from is { } f ? toLocal(f.ToUniversalTime()).ToString("dd.MM.yyyy") : "…")} – " +
        $"{(to is { } t ? toLocal(t.ToUniversalTime()).AddSeconds(-1).ToString("dd.MM.yyyy") : "…")}";

    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string PdfType = "application/pdf";

    private static bool HasPrice(RideReportRow r) => r.Status == RideStatus.Completed && r.FinalPrice is not null;

    private static string[] Heads(bool withCommission, Func<string, string> T) =>
    [
        T("Date"), T("Ride"), T("Status"), T("Customer"), T("From"), T("To"), T("Driver"), T("Vehicle"), T("Payment"),
        T("Full price €"), T("Discount €"), T("Paid €"), T("VAT %"), T("VAT €"), T("Net €"),
        .. withCommission ? new[] { T("Commission %"), T("Commission €") } : [],
    ];

    private static string Status(RideReportRow r, Func<string, string> T) => r.Status switch
    {
        RideStatus.Ordered => T("Ordered"),
        RideStatus.Assigning => T("Assigning"),
        RideStatus.Assigned => T("Assigned"),
        RideStatus.PickedUp => T("Picked up"),
        RideStatus.Completed => T("Completed"),
        RideStatus.Cancelled => T("Cancelled"),
        RideStatus.NoShow => T("No-show"),
        _ => T("Deleted"),
    };

    // ---------------- Excel ----------------

    public static byte[] Excel(List<RideReportRow> rows, RideReportTotals totals, string title, string subtitle,
        bool withCommission, string lang, Func<DateTime, DateTime> toLocal)
    {
        string T(string text) => Messages.T(text, lang);
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(T("Rides"));
        ws.Cell(1, 1).Value = title;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = subtitle;

        var head = Heads(withCommission, T);
        const int top = 4;
        for (var i = 0; i < head.Length; i++) ws.Cell(top, i + 1).Value = head[i];
        var row = top + 1;
        foreach (var r in rows)
        {
            ws.Cell(row, 1).Value = toLocal(r.At);
            ws.Cell(row, 1).Style.DateFormat.Format = "dd.mm.yyyy hh:mm";
            ws.Cell(row, 2).Value = r.Id;
            ws.Cell(row, 3).Value = Status(r, T);
            ws.Cell(row, 4).Value = r.Customer ?? "";
            ws.Cell(row, 5).Value = r.Pickup;
            ws.Cell(row, 6).Value = r.Destination ?? "";
            ws.Cell(row, 7).Value = r.Driver ?? "";
            ws.Cell(row, 8).Value = r.Vehicle ?? "";
            ws.Cell(row, 9).Value = r.PaymentType ?? "";
            if (HasPrice(r))
            {
                ws.Cell(row, 10).Value = r.FullPrice ?? r.FinalPrice!.Value;
                ws.Cell(row, 11).Value = r.DiscountAmount ?? 0;
                ws.Cell(row, 12).Value = r.FinalPrice!.Value;
                if (r.VatPercent is { } vp) ws.Cell(row, 13).Value = vp;
                if (r.VatAmount is { } va) ws.Cell(row, 14).Value = va;
                if (r.NetPrice is { } np) ws.Cell(row, 15).Value = np;
                if (withCommission)
                {
                    if (r.MonthlyPayment == true) ws.Cell(row, 16).Value = T("monthly");
                    else if (r.CommissionPercent is { } cp) ws.Cell(row, 16).Value = cp;
                    ws.Cell(row, 17).Value = r.CommissionAmount
                        ?? Math.Round(r.FinalPrice!.Value * (r.CommissionPercent ?? 0) / 100, 2);
                }
            }
            row++;
        }
        ws.Cell(row, 1).Value = T("Total");
        ws.Cell(row, 2).Value = totals.Rides;
        ws.Cell(row, 10).Value = totals.FullPrice;
        ws.Cell(row, 11).Value = totals.Discount;
        ws.Cell(row, 12).Value = totals.Paid;
        ws.Cell(row, 14).Value = totals.Vat;
        ws.Cell(row, 15).Value = totals.Net;
        if (withCommission) ws.Cell(row, 17).Value = totals.Commission ?? 0;
        ws.Row(row).Style.Font.Bold = true;

        var headRange = ws.Range(top, 1, top, head.Length);
        headRange.Style.Font.Bold = true;
        headRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8ECF2");
        headRange.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        ws.Range(row, 1, row, head.Length).Style.Border.TopBorder = XLBorderStyleValues.Thin;
        foreach (var c in withCommission ? new[] { 10, 11, 12, 14, 15, 17 } : [10, 11, 12, 14, 15])
            ws.Column(c).Style.NumberFormat.Format = "#,##0.00";
        ws.SheetView.FreezeRows(top);
        ws.Columns(1, head.Length).AdjustToContents(top, row);
        foreach (var c in new[] { 4, 5, 6 }) ws.Column(c).Width = Math.Min(ws.Column(c).Width, 40);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ---------------- PDF (A4 landscape) ----------------

    static RideReport()
    {
        GlobalFontSettings.FontResolver ??= new InvoiceFonts();
    }

    public static byte[] Pdf(List<RideReportRow> rows, RideReportTotals totals, string title, string subtitle,
        bool withCommission, string lang, Func<DateTime, DateTime> toLocal)
    {
        string T(string text) => Messages.T(text, lang);
        var culture = lang switch
        {
            "sl" => CultureInfo.GetCultureInfo("sl-SI"),
            "de" => CultureInfo.GetCultureInfo("de-DE"),
            "sr" => CultureInfo.GetCultureInfo("sr-Latn-RS"),
            _ => CultureInfo.GetCultureInfo("en-GB"),
        };
        string M(decimal v) => v.ToString("N2", culture);
        var shade = new Color(0xf3, 0xf4, 0xf6);
        var muted = new Color(0x6b, 0x72, 0x80);

        var doc = new Document();
        doc.Info.Title = title;
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = InvoiceFonts.Family;
        normal.Font.Size = 7;

        var section = doc.AddSection();
        var page = section.PageSetup;
        page.PageFormat = PageFormat.A4;
        page.Orientation = Orientation.Landscape;
        page.TopMargin = page.BottomMargin = Unit.FromCentimeter(1.2);
        page.LeftMargin = page.RightMargin = Unit.FromCentimeter(1.0);
        page.FooterDistance = Unit.FromCentimeter(0.5);
        var width = Unit.FromCentimeter(29.7 - 2.0);

        var h = section.AddParagraph(title);
        h.Format.Font = new Font { Size = 13, Bold = true };
        var sub = section.AddParagraph(subtitle);
        sub.Format.Font.Color = muted;
        sub.Format.SpaceAfter = Unit.FromCentimeter(0.3);

        // date, #, status, customer, from, to, driver, vehicle, payment, full, discount, paid, vat %, vat, net, [comm %, comm]
        double[] widths = withCommission
            ? [0.065, 0.04, 0.05, 0.09, 0.13, 0.12, 0.08, 0.05, 0.05, 0.045, 0.04, 0.045, 0.03, 0.04, 0.045, 0.03, 0.045]
            : [0.07, 0.045, 0.055, 0.10, 0.15, 0.14, 0.09, 0.055, 0.055, 0.05, 0.045, 0.05, 0.035, 0.045, 0.05];
        var table = section.AddTable();
        table.Borders.Bottom.Width = 0.3;
        table.Borders.Bottom.Color = new Color(0xd1, 0xd5, 0xdb);
        var sum = widths.Sum();
        foreach (var w in widths) table.AddColumn(width * (w / sum));
        const int firstMoney = 9;

        var heads = Heads(withCommission, T);
        var th = table.AddRow();
        th.HeadingFormat = true;
        th.Shading.Color = shade;
        th.Format.Font.Bold = true;
        for (var i = 0; i < heads.Length; i++)
        {
            var p = th.Cells[i].AddParagraph(heads[i]);
            if (i >= firstMoney) p.Format.Alignment = ParagraphAlignment.Right;
        }

        foreach (var r in rows)
        {
            var tr = table.AddRow();
            string[] cells =
            [
                toLocal(r.At).ToString("g", culture), r.Id.ToString(culture), Status(r, T), r.Customer ?? "", r.Pickup,
                r.Destination ?? "", r.Driver ?? "", r.Vehicle ?? "", r.PaymentType ?? "",
                .. HasPrice(r)
                    ? new[]
                    {
                        M(r.FullPrice ?? r.FinalPrice!.Value), M(r.DiscountAmount ?? 0), M(r.FinalPrice!.Value),
                        r.VatPercent?.ToString("0.##", culture) ?? "", r.VatAmount is { } va ? M(va) : "",
                        r.NetPrice is { } np ? M(np) : "",
                    }
                    : ["", "", "", "", "", ""],
                .. withCommission
                    ? HasPrice(r)
                        ? new[]
                        {
                            r.MonthlyPayment == true ? T("monthly") : r.CommissionPercent?.ToString("0.##", culture) ?? "",
                            M(r.CommissionAmount ?? Math.Round(r.FinalPrice!.Value * (r.CommissionPercent ?? 0) / 100, 2)),
                        }
                        : ["", ""]
                    : [],
            ];
            for (var i = 0; i < cells.Length; i++)
            {
                var p = tr.Cells[i].AddParagraph(cells[i]);
                if (i >= firstMoney) p.Format.Alignment = ParagraphAlignment.Right;
            }
        }

        var tt = table.AddRow();
        tt.Shading.Color = shade;
        tt.Format.Font.Bold = true;
        tt.Cells[0].AddParagraph(T("Total"));
        tt.Cells[1].AddParagraph(totals.Rides.ToString(culture));
        decimal?[] money = [totals.FullPrice, totals.Discount, totals.Paid, null, totals.Vat, totals.Net,
            .. withCommission ? new decimal?[] { null, totals.Commission ?? 0 } : []];
        for (var i = 0; i < money.Length; i++)
            if (money[i] is { } v) tt.Cells[firstMoney + i].AddParagraph(M(v)).Format.Alignment = ParagraphAlignment.Right;

        var pn = section.Footers.Primary.AddParagraph();
        pn.Format.Alignment = ParagraphAlignment.Right;
        pn.Format.Font = new Font { Size = 7, Color = muted };
        pn.AddText($"{title} · ");
        pn.AddPageField();
        pn.AddText(" / ");
        pn.AddNumPagesField();

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        using var ms = new MemoryStream();
        renderer.PdfDocument.Save(ms, false);
        return ms.ToArray();
    }
}
