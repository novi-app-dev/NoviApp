using System.Globalization;
using System.Net;
using System.Text;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Services.Mail;

/// <summary>What the ride-end email says about a ride (times already in local time).</summary>
public record RideMailContent(
    long RideId, string? CompanyName, string? PassengerName,
    string PickupAddress, IReadOnlyList<string> Stops, string? DestinationAddress,
    DateTime OrderedAt, DateTime? PickedUpAt, DateTime? CompletedAt,
    decimal? DistanceKm, string? Driver, string? DriverNumber, string? Vehicle, string? PaymentType,
    decimal? FinalPrice, decimal? FullPrice, decimal? DiscountAmount, decimal? DiscountPercent,
    decimal? VatPercent, decimal? VatAmount, string? InvoiceNumber, bool HasMap, bool PlannedRoute,
    InvoiceSettings Issuer, bool ForAppUser = false);

/// <summary>
/// The ride-end email: subject, HTML (inline styles and tables, so every mail client shows it the same) and a plain
/// text part. Labels go through the Messages catalog (en, sl, de, sr). The map picture is referenced as cid:route.
/// </summary>
public static class RideEmailTemplate
{
    public const string MapContentId = "route";

    public static CultureInfo Culture(string lang) => CultureInfo.GetCultureInfo(lang switch
    {
        "sl" => "sl-SI", "de" => "de-DE", "sr" => "sr-Latn-RS", _ => "en-GB",
    });

    public static (string Subject, string Html, string Text) Build(RideMailContent m, string lang)
    {
        var c = Culture(lang);
        string T(string text) => Messages.T(text, lang);
        string When(DateTime t) => t.ToString("d", c) + " " + t.ToString("HH:mm", c);
        string Money(decimal v) => v.ToString("N2", c) + " €";

        var date = (m.CompletedAt ?? m.OrderedAt).ToString("d", c);
        var subject = Messages.T("Ride #{0} – {1}", lang, m.RideId, date);

        // rows of the summary table: label, value (null values are left out)
        var rows = new List<(string Label, string? Value, bool Strong)>
        {
            (T("Company"), m.CompanyName, false),
            (T("Passenger"), m.PassengerName, false),
            (T("Pickup"), m.PickupAddress, false),
        };
        for (var i = 0; i < m.Stops.Count; i++) rows.Add((Messages.T("Stop {0}", lang, i + 1), m.Stops[i], false));
        rows.Add((T("Destination"), m.DestinationAddress, false));
        rows.Add((T("Ordered at"), When(m.OrderedAt), false));
        rows.Add((T("Picked up at"), m.PickedUpAt is { } p ? When(p) : null, false));
        rows.Add((T("Completed at"), m.CompletedAt is { } d ? When(d) : null, false));
        if (m.PickedUpAt is { } from && m.CompletedAt is { } to && to > from)
            rows.Add((T("Duration"), $"{Math.Max(1, (int)Math.Round((to - from).TotalMinutes))} min", false));
        rows.Add((T("Distance"), m.DistanceKm is { } km ? km.ToString("0.0", c) + " km" : null, false));
        rows.Add((T("Driver"), m.Driver is null ? null : m.DriverNumber is { Length: > 0 } n ? $"{m.Driver} ({n})" : m.Driver, false));
        rows.Add((T("Vehicle"), m.Vehicle, false));
        rows.Add((T("Payment"), m.PaymentType, false));
        if (m.DiscountAmount is > 0 && m.FullPrice is { } full)
        {
            rows.Add((T("Full price"), Money(full), false));
            rows.Add((T("Discount"), $"−{Money(m.DiscountAmount.Value)}" + (m.DiscountPercent is { } dp ? $" ({dp.ToString("0.##", c)} %)" : ""), false));
        }
        rows.Add((T("Price"), m.FinalPrice is { } price ? Money(price) : null, true));
        if (m.VatPercent is { } vp && m.VatAmount is { } va)
            rows.Add((Messages.T("VAT {0} %", lang, vp.ToString("0.##", c)), Money(va), false));
        rows.Add((T("Invoice"), m.InvoiceNumber, false));
        var shown = rows.Where(r => !string.IsNullOrWhiteSpace(r.Value)).ToList();

        var issuer = m.Issuer;
        var issuerName = issuer.IssuerName?.Trim() is { Length: > 0 } name ? name : "Taxi";
        var contact = new[] { issuer.Address, issuer.PostCity, issuer.Phone, issuer.Email, issuer.Web }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).ToList();
        var lead = m.ForAppUser ? T("Your ride has been completed.")
            : m.CompanyName is { Length: > 0 } company
            ? Messages.T("The ride ordered by {0} has been completed.", lang, company)
            : T("The ride has been completed.");

        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">")
            .Append("<title>").Append(E(subject)).Append("</title></head>")
            .Append("<body style=\"margin:0;padding:0;background:#f3f4f6;font-family:Arial,Helvetica,sans-serif;color:#1f2937\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#f3f4f6\"><tr><td align=\"center\" style=\"padding:24px 12px\">")
            .Append("<table role=\"presentation\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:600px;width:100%;background:#ffffff;border-radius:8px;overflow:hidden\">")
            // header
            .Append("<tr><td style=\"background:#1f2937;color:#ffffff;padding:18px 24px;font-size:18px;font-weight:bold\">")
            .Append(E(issuerName)).Append("</td></tr>")
            .Append("<tr><td style=\"padding:20px 24px 8px\"><div style=\"font-size:20px;font-weight:bold;margin-bottom:6px\">")
            .Append(E(T("Ride completed"))).Append(" · #").Append(m.RideId).Append("</div>")
            .Append("<div style=\"font-size:14px;color:#4b5563\">").Append(E(lead)).Append("</div></td></tr>");
        if (m.HasMap)
            html.Append("<tr><td style=\"padding:12px 24px 0\"><img src=\"cid:").Append(MapContentId)
                .Append("\" width=\"552\" alt=\"").Append(E(T("Route driven"))).Append("\" style=\"display:block;width:100%;max-width:552px;height:auto;border-radius:6px;border:1px solid #e5e7eb\">")
                .Append("<div style=\"font-size:12px;color:#6b7280;padding-top:4px\">")
                .Append(E(m.PlannedRoute ? T("Planned route (the car's track is not available)") : T("Route driven")))
                .Append("</div></td></tr>");
        html.Append("<tr><td style=\"padding:16px 24px\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px;border-collapse:collapse\">");
        foreach (var (label, value, strong) in shown)
            html.Append("<tr><td style=\"padding:7px 12px 7px 0;color:#6b7280;border-bottom:1px solid #f0f0f0;white-space:nowrap;vertical-align:top;width:35%\">")
                .Append(E(label)).Append("</td><td style=\"padding:7px 0;border-bottom:1px solid #f0f0f0;")
                .Append(strong ? "font-weight:bold;font-size:16px" : "").Append("\">").Append(E(value)).Append("</td></tr>");
        html.Append("</table></td></tr>");
        if (m.InvoiceNumber is not null)
            html.Append("<tr><td style=\"padding:0 24px 12px;font-size:13px;color:#4b5563\">")
                .Append(E(Messages.T("Invoice {0} is attached.", lang, m.InvoiceNumber))).Append(' ')
                .Append(E(T("The price includes VAT."))).Append("</td></tr>");
        html.Append("<tr><td style=\"padding:8px 24px 20px;font-size:14px\">").Append(E(T("Thank you for riding with us."))).Append("</td></tr>")
            .Append("<tr><td style=\"background:#f9fafb;padding:14px 24px;font-size:12px;color:#6b7280;line-height:1.5\">")
            .Append("<strong>").Append(E(issuerName)).Append("</strong>");
        if (contact.Count > 0) html.Append("<br>").Append(string.Join(" · ", contact.Select(E)));
        if (!string.IsNullOrWhiteSpace(issuer.FooterText)) html.Append("<br>").Append(E(issuer.FooterText.Trim()).Replace("\n", "<br>"));
        html.Append("</td></tr></table></td></tr></table></body></html>");

        var text = new StringBuilder();
        text.AppendLine($"{T("Ride completed")} · #{m.RideId}").AppendLine(lead).AppendLine();
        foreach (var (label, value, _) in shown) text.AppendLine($"{label}: {value}");
        text.AppendLine();
        if (m.InvoiceNumber is not null) text.AppendLine(Messages.T("Invoice {0} is attached.", lang, m.InvoiceNumber));
        text.AppendLine(T("Thank you for riding with us.")).AppendLine().AppendLine(issuerName);
        if (contact.Count > 0) text.AppendLine(string.Join(" · ", contact));
        return (subject, html.ToString(), text.ToString());
    }
}
