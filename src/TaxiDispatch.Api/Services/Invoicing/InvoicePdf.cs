using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Services.Invoicing;

/// <summary>
/// The invoice as an A4 PDF (MigraDoc, MIT license): header with logo + issuer, customer and invoice facts, the ride
/// line with net / VAT / total, payment instructions and a footer on every page. Texts in the user's language
/// (Messages catalog); the data is printed as frozen in the invoice.
/// </summary>
public static class InvoicePdf
{
    private static readonly Color Accent = new(0x1d, 0x4e, 0xd8);
    private static readonly Color Muted = new(0x6b, 0x72, 0x80);
    private static readonly Color Line = new(0xd1, 0xd5, 0xdb);
    private static readonly Color Shade = new(0xf3, 0xf4, 0xf6);

    static InvoicePdf()
    {
        GlobalFontSettings.FontResolver ??= new InvoiceFonts();
    }

    public static byte[] Render(Invoice invoice, byte[]? logo, string lang)
    {
        var d = invoice.Data;
        string T(string text) => Messages.T(text, lang);
        string Tf(string template, string value) => Messages.T(template, lang, value);
        var culture = lang switch
        {
            "sl" => CultureInfo.GetCultureInfo("sl-SI"),
            "de" => CultureInfo.GetCultureInfo("de-DE"),
            "sr" => CultureInfo.GetCultureInfo("sr-Latn-RS"),
            _ => CultureInfo.GetCultureInfo("en-GB"),
        };
        string Money(decimal v) => v.ToString("N2", culture) + " €";
        string Date(DateOnly v) => v.ToString("d", culture);

        var doc = new Document();
        doc.Info.Title = $"{T("Invoice")} {invoice.Number}";
        doc.Info.Author = d.Issuer.Name;
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = InvoiceFonts.Family;
        normal.Font.Size = 9.5;

        var section = doc.AddSection();
        var page = section.PageSetup;
        page.PageFormat = PageFormat.A4;
        page.TopMargin = Unit.FromCentimeter(1.6);
        page.LeftMargin = page.RightMargin = Unit.FromCentimeter(1.8);
        page.BottomMargin = Unit.FromCentimeter(3.0);
        page.FooterDistance = Unit.FromCentimeter(1.0);
        var width = Unit.FromCentimeter(21 - 3.6);

        // ---- header: logo left, issuer right ----
        var head = section.AddTable();
        head.AddColumn(width * 0.45);
        head.AddColumn(width * 0.55);
        var headRow = head.AddRow();
        if (logo is { Length: > 0 })
        {
            var img = headRow.Cells[0].AddImage("base64:" + Convert.ToBase64String(logo));
            img.LockAspectRatio = true;
            img.Width = Unit.FromCentimeter(4.5);
            img.Height = Unit.FromCentimeter(2.2);
        }
        else headRow.Cells[0].AddParagraph(d.Issuer.Name).Format.Font = new Font { Size = 16, Bold = true, Color = Accent };
        var issuer = headRow.Cells[1];
        issuer.Format.Alignment = ParagraphAlignment.Right;
        issuer.AddParagraph(d.Issuer.Name).Format.Font.Bold = true;
        foreach (var l in new[] { d.Issuer.Address, d.Issuer.PostCity })
            if (!string.IsNullOrWhiteSpace(l)) issuer.AddParagraph(l);
        AddLabelled(issuer, T("Tax number"), d.Issuer.TaxId);
        AddLabelled(issuer, T("VAT ID"), d.Issuer.VatId);
        AddLabelled(issuer, T("Registration number"), d.Issuer.RegistrationNumber);
        foreach (var l in new[] { d.Issuer.Phone, d.Issuer.Email, d.Issuer.Web })
            if (!string.IsNullOrWhiteSpace(l)) issuer.AddParagraph(l).Format.Font.Color = Muted;

        Spacer(section, 0.8);
        var title = section.AddParagraph($"{T("Invoice")} {invoice.Number}");
        title.Format.Font = new Font { Size = 18, Bold = true, Color = Accent };
        title.Format.SpaceAfter = Unit.FromCentimeter(0.4);

        // ---- customer left, invoice facts right ----
        var meta = section.AddTable();
        meta.AddColumn(width * 0.55);
        meta.AddColumn(width * 0.45);
        var metaRow = meta.AddRow();
        var cust = metaRow.Cells[0];
        Small(cust.AddParagraph(T("Customer")));
        cust.AddParagraph(string.IsNullOrWhiteSpace(d.Customer.Name) ? T("Private customer") : d.Customer.Name).Format.Font.Bold = true;
        foreach (var l in new[] { d.Customer.Address, d.Customer.PostCode })
            if (!string.IsNullOrWhiteSpace(l)) cust.AddParagraph(l);
        AddLabelled(cust, T("Tax number"), d.Customer.TaxId);

        var facts = metaRow.Cells[1].Elements.AddTable();
        facts.AddColumn(width * 0.22);
        facts.AddColumn(width * 0.23);
        void Fact(string label, string value)
        {
            var r = facts.AddRow();
            Small(r.Cells[0].AddParagraph(label));
            r.Cells[1].AddParagraph(value).Format.Alignment = ParagraphAlignment.Right;
        }
        Fact(T("Invoice number"), invoice.Number);
        Fact(T("Date of issue"), Date(d.IssueDate));
        Fact(T("Date of service"), Date(DateOnly.FromDateTime(d.ServiceAt)));
        if (d.DueDate is { } due) Fact(T("Due date"), Date(due));
        Fact(T("Ride"), $"#{d.Ride.Id}");

        Spacer(section, 0.7);

        // ---- the ride line ----
        var lines = section.AddTable();
        lines.Borders.Bottom.Width = 0.5;
        lines.Borders.Bottom.Color = Line;
        foreach (var w in new[] { 0.46, 0.12, 0.14, 0.12, 0.16 }) lines.AddColumn(width * w);
        var th = lines.AddRow();
        th.HeadingFormat = true;
        th.Shading.Color = Shade;
        th.Format.Font.Bold = true;
        th.TopPadding = th.BottomPadding = Unit.FromPoint(4);
        string[] heads = [T("Description"), T("Net"), Tf("VAT {0} %", invoice.VatPercent.ToString("0.##", culture)), T("VAT"), T("Total")];
        for (var i = 0; i < heads.Length; i++)
        {
            var p = th.Cells[i].AddParagraph(heads[i]);
            if (i > 0) p.Format.Alignment = ParagraphAlignment.Right;
        }
        var tr = lines.AddRow();
        tr.TopPadding = tr.BottomPadding = Unit.FromPoint(5);
        var desc = tr.Cells[0];
        desc.AddParagraph(T("Taxi ride")).Format.Font.Bold = true;
        var route = string.Join(" → ", new[] { d.Ride.PickupAddress }.Concat(d.Ride.Stops).Concat(
            string.IsNullOrWhiteSpace(d.Ride.DestinationAddress) ? [] : new[] { d.Ride.DestinationAddress! }));
        desc.AddParagraph(route);
        var info = new List<string> { d.ServiceAt.ToString("g", culture) };
        if (d.Ride.DistanceKm is { } km) info.Add($"{km.ToString("0.#", culture)} km");
        if (d.Ride.WaitMinutes is > 0) info.Add(Tf("waiting {0} min", d.Ride.WaitMinutes.Value.ToString(culture)));
        if (!string.IsNullOrWhiteSpace(d.Ride.PassengerName)) info.Add($"{T("Passenger")}: {d.Ride.PassengerName}");
        if (d.DiscountPercent is { } disc) info.Add(Tf("discount {0} %", disc.ToString("0.##", culture)));
        Small(desc.AddParagraph(string.Join(" · ", info)));
        var who = new[] { d.Ride.Driver is null ? null : $"{T("Driver")}: {d.Ride.Driver}", d.Ride.Vehicle is null ? null : $"{T("Vehicle")}: {d.Ride.Vehicle}" }
            .Where(s => s is not null);
        if (who.Any()) Small(desc.AddParagraph(string.Join(" · ", who)));
        tr.Cells[1].AddParagraph(Money(invoice.Net));
        tr.Cells[2].AddParagraph(invoice.VatPercent.ToString("0.##", culture) + " %");
        tr.Cells[3].AddParagraph(Money(invoice.Vat));
        tr.Cells[4].AddParagraph(Money(invoice.Gross));
        for (var i = 1; i < 5; i++) tr.Cells[i].Format.Alignment = ParagraphAlignment.Right;

        // ---- totals ----
        Spacer(section, 0.3);
        var totals = section.AddTable();
        totals.AddColumn(width * 0.6);
        totals.AddColumn(width * 0.22);
        totals.AddColumn(width * 0.18);
        void Total(string label, string value, bool strong = false)
        {
            var r = totals.AddRow();
            r.TopPadding = r.BottomPadding = Unit.FromPoint(strong ? 4 : 2);
            r.Cells[1].AddParagraph(label);
            r.Cells[2].AddParagraph(value).Format.Alignment = ParagraphAlignment.Right;
            if (!strong) return;
            r.Cells[1].Shading.Color = r.Cells[2].Shading.Color = Shade;
            r.Format.Font = new Font { Bold = true, Size = 11 };
        }
        Total(T("Total without VAT"), Money(invoice.Net));
        Total(Tf("VAT {0} %", invoice.VatPercent.ToString("0.##", culture)), Money(invoice.Vat));
        Total(T("Total to pay"), Money(invoice.Gross), strong: true);

        // ---- payment ----
        Spacer(section, 0.8);
        if (d.DueDate is { } dueDate)
        {
            section.AddParagraph(Tf("Please pay by {0}", Date(dueDate))).Format.Font.Bold = true;
            if (!string.IsNullOrWhiteSpace(d.Issuer.Iban))
                section.AddParagraph($"IBAN {d.Issuer.Iban}{(string.IsNullOrWhiteSpace(d.Issuer.Bank) ? "" : $" · {d.Issuer.Bank}")}{(string.IsNullOrWhiteSpace(d.Issuer.Swift) ? "" : $" · BIC {d.Issuer.Swift}")}");
            section.AddParagraph($"{T("Reference")}: SI00 {invoice.Number.Replace(" ", "")}");
        }
        else
            section.AddParagraph(d.PaidWith is null ? T("Paid") : Tf("Paid ({0})", d.PaidWith)).Format.Font.Bold = true;
        Small(section.AddParagraph(T("The price includes VAT.")));

        // ---- footer on every page ----
        var footer = section.Footers.Primary;
        var fl = footer.AddParagraph();
        fl.Format.Borders.Top.Width = 0.5;
        fl.Format.Borders.Top.Color = Line;
        fl.Format.SpaceBefore = Unit.FromPoint(4);
        fl.Format.Alignment = ParagraphAlignment.Center;
        fl.Format.Font = new Font { Size = 7.5, Color = Muted };
        var parts = new[] { d.Issuer.Name, d.Issuer.Address, d.Issuer.PostCity,
            d.Issuer.VatId is null ? null : $"{T("VAT ID")} {d.Issuer.VatId}",
            d.Issuer.Iban is null ? null : $"IBAN {d.Issuer.Iban}" }.Where(s => !string.IsNullOrWhiteSpace(s));
        fl.AddText(string.Join(" · ", parts));
        if (!string.IsNullOrWhiteSpace(d.FooterText))
        {
            var ft = footer.AddParagraph(d.FooterText);
            ft.Format.Alignment = ParagraphAlignment.Center;
            ft.Format.Font = new Font { Size = 7.5, Color = Muted };
        }
        var pn = footer.AddParagraph();
        pn.Format.Alignment = ParagraphAlignment.Right;
        pn.Format.Font = new Font { Size = 7.5, Color = Muted };
        pn.AddText($"{invoice.Number} · ");
        pn.AddPageField();
        pn.AddText(" / ");
        pn.AddNumPagesField();

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        using var ms = new MemoryStream();
        renderer.PdfDocument.Save(ms, false);
        return ms.ToArray();
    }

    private static void AddLabelled(Cell cell, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) cell.AddParagraph($"{label}: {value}");
    }

    private static void Small(Paragraph p)
    {
        p.Format.Font.Size = 8;
        p.Format.Font.Color = Muted;
    }

    private static void Spacer(Section s, double cm) => s.AddParagraph().Format.SpaceBefore = Unit.FromCentimeter(cm);
}

/// <summary>
/// Fonts for the invoice PDF (PDFsharp needs them on Linux): DejaVu Sans from the system (Docker image: fonts-dejavu-core),
/// Arial on Windows. Covers Slovenian / Serbian letters (č, š, ž, ć, đ).
/// </summary>
public sealed class InvoiceFonts : IFontResolver
{
    public const string Family = "InvoiceSans";

    private static readonly (string Regular, string Bold)[] Candidates =
    [
        ("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"),
        ("/usr/share/fonts/dejavu/DejaVuSans.ttf", "/usr/share/fonts/dejavu/DejaVuSans-Bold.ttf"),
        (Path.Combine(AppContext.BaseDirectory, "Fonts", "DejaVuSans.ttf"), Path.Combine(AppContext.BaseDirectory, "Fonts", "DejaVuSans-Bold.ttf")),
        (@"C:\Windows\Fonts\arial.ttf", @"C:\Windows\Fonts\arialbd.ttf"),
    ];

    private static readonly Lazy<(string Regular, string Bold)> Files = new(() =>
        Candidates.FirstOrDefault(c => File.Exists(c.Regular) && File.Exists(c.Bold)) is { Regular: not null } found
            ? found
            : throw new InvalidOperationException("No font for invoice PDFs: install fonts-dejavu-core (DejaVu Sans)."));

    /// <summary>The bold font file, null when none is installed (the ride-end email's map labels use it too).</summary>
    public static string? BoldFile => Candidates.FirstOrDefault(c => File.Exists(c.Bold)).Bold;

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) => new(bold ? "bold" : "regular");

    public byte[]? GetFont(string faceName) => File.ReadAllBytes(faceName == "bold" ? Files.Value.Bold : Files.Value.Regular);
}
