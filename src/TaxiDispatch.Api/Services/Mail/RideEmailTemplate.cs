using System.Globalization;
using System.Net;
using System.Text;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Services.Mail;

/// <summary>What the ride-end email says about a ride (times already in local time).</summary>
/// <param name="GreetName">First name for "Thank you for riding with us, …" (app user / passenger); null = none.</param>
/// <param name="RatingLinks">Links for 1…5 stars; null = no rating block (App:PublicUrl not set).</param>
/// <param name="HasLogo">The issuer's logo is attached as cid:logo.</param>
public record RideMailContent(
    long RideId, string? CompanyName, string? PassengerName,
    string PickupAddress, IReadOnlyList<string> Stops, string? DestinationAddress,
    DateTime OrderedAt, DateTime? PickedUpAt, DateTime? CompletedAt,
    decimal? DistanceKm, string? Driver, string? DriverNumber, string? Vehicle, string? PaymentType,
    decimal? FinalPrice, decimal? FullPrice, decimal? DiscountAmount, decimal? DiscountPercent,
    decimal? VatPercent, decimal? VatAmount, string? InvoiceNumber, bool HasMap, bool PlannedRoute,
    InvoiceSettings Issuer, bool ForAppUser = false, string? GreetName = null,
    IReadOnlyList<string>? RatingLinks = null, bool HasLogo = false);

/// <summary>
/// The ride-end email, laid out like the ride receipts of the big ride apps (user's picks): logo, total on top, map +
/// timeline, rating stars, ride details, fare block, help buttons, legal footer. Inline styles and tables, so every
/// mail client shows it the same; a plain text part says the same. Labels via the Messages catalog (en, sl, de, sr).
/// Pictures: the map as cid:route, the logo as cid:logo.
/// </summary>
public static class RideEmailTemplate
{
    public const string MapContentId = "route";
    public const string LogoContentId = "logo";

    private const string Dark = "#1f2937";
    private const string Muted = "#6b7280";
    private const string Line = "#e5e7eb";

    public static CultureInfo Culture(string lang) => CultureInfo.GetCultureInfo(lang switch
    {
        "sl" => "sl-SI", "de" => "de-DE", "sr" => "sr-Latn-RS", _ => "en-GB",
    });

    public static (string Subject, string Html, string Text) Build(RideMailContent m, string lang)
    {
        var c = Culture(lang);
        string T(string text) => Messages.T(text, lang);
        string Nice(string? s) => TextCase.Nice(s, lang) ?? "";
        string Time(DateTime t) => t.ToString("HH:mm", c);
        string When(DateTime t) => t.ToString("d", c) + " " + Time(t);
        string Money(decimal v) => v.ToString("N2", c) + " €";
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");

        var rideAt = m.PickedUpAt ?? m.OrderedAt;
        var day = rideAt.ToString("ddd, d MMM", c);
        var price = m.FinalPrice is { } fp ? Money(fp) : null;
        var subject = m.ForAppUser || m.CompanyName is null
            ? price is null ? Messages.T("Your ride on {0} at {1}", lang, day, Time(rideAt))
                : Messages.T("Your ride on {0} at {1} – {2}", lang, day, Time(rideAt), price)
            : price is null ? Messages.T("Ride #{0} on {1} at {2}", lang, m.RideId, day, Time(rideAt))
                : Messages.T("Ride #{0} on {1} at {2} – {3}", lang, m.RideId, day, Time(rideAt), price);

        var pickup = Nice(m.PickupAddress);
        var destination = Nice(m.DestinationAddress);
        var stops = m.Stops.Select(Nice).ToList();
        var preheader = string.IsNullOrEmpty(destination) ? pickup : $"{pickup} → {destination}";
        var lead = m.ForAppUser
            ? m.GreetName is { Length: > 0 } g ? Messages.T("Thank you for riding with us, {0}.", lang, Nice(g)) : T("Your ride has been completed.")
            : m.CompanyName is { Length: > 0 } company
                ? Messages.T("The ride ordered by {0} has been completed.", lang, company)
                : T("The ride has been completed.");

        var minutes = m.PickedUpAt is { } from && m.CompletedAt is { } to && to > from
            ? Math.Max(1, (int)Math.Round((to - from).TotalMinutes)) : (int?)null;
        var stats = string.Join(" · ", new[]
        {
            m.DistanceKm is { } km ? km.ToString("0.0", c) + " km" : null,
            minutes is { } min ? $"{min} min" : null,
        }.Where(s => s is not null));

        // ride details (null values left out)
        var driver = m.Driver is null ? null : Nice(m.Driver) + (m.DriverNumber is { Length: > 0 } n ? $" ({n})" : "");
        var details = new List<(string Label, string? Value)>
        {
            (T("Company"), m.CompanyName),
            (T("Passenger"), m.PassengerName is null ? null : Nice(m.PassengerName)),
            (T("Driver"), driver),
            (T("Vehicle"), m.Vehicle),
            (T("Ordered at"), When(m.OrderedAt)),
            (T("Ride number"), $"#{m.RideId}"),
        }.Where(r => !string.IsNullOrWhiteSpace(r.Value)).ToList();

        // fare block
        var fare = new List<(string Label, string Value, bool Strong)>();
        if (m.FinalPrice is { } total)
        {
            if (m.DiscountAmount is > 0 && m.FullPrice is { } full)
            {
                fare.Add((T("Full price"), Money(full), false));
                fare.Add((T("Discount") + (m.DiscountPercent is { } dp ? $" {dp.ToString("0.##", c)} %" : ""),
                    "−" + Money(m.DiscountAmount.Value), false));
            }
            if (m.VatPercent is { } vp && m.VatAmount is { } va)
            {
                fare.Add((T("Net"), Money(total - va), false));
                fare.Add((Messages.T("VAT {0} %", lang, vp.ToString("0.##", c)), Money(va), false));
            }
            fare.Add((T("Total"), Money(total), true));
        }
        var paid = m.PaymentType is { Length: > 0 } pt ? Messages.T("Paid: {0}", lang, pt) : null;

        var issuer = m.Issuer;
        var issuerName = issuer.IssuerName?.Trim() is { Length: > 0 } name ? name : "Taxi";
        var legal = new[]
        {
            issuer.TaxId is { Length: > 0 } tax ? $"{T("Tax number")}: {tax.Trim()}" : null,
            issuer.VatId is { Length: > 0 } vat ? $"{T("VAT ID")}: {vat.Trim()}" : null,
            issuer.RegistrationNumber is { Length: > 0 } reg ? $"{T("Registration number")}: {reg.Trim()}" : null,
        }.OfType<string>().ToList();
        var address = new[] { issuer.Address, issuer.PostCity }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).ToList();
        var contact = new[] { issuer.Phone, issuer.Email, issuer.Web }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()).ToList();

        // help buttons: email to the office with the ride number, call to book
        var buttons = new List<(string Label, string Href)>();
        if (issuer.Email?.Trim() is { Length: > 0 } office)
        {
            buttons.Add((T("Lost something?"), Mailto(office, Messages.T("Lost item – ride #{0}", lang, m.RideId))));
            buttons.Add((T("Help with this ride"), Mailto(office, Messages.T("Ride #{0}", lang, m.RideId))));
        }
        if (issuer.Phone?.Trim() is { Length: > 0 } phone)
            buttons.Add((T("Book a taxi"), "tel:" + new string(phone.Where(ch => char.IsDigit(ch) || ch == '+').ToArray())));

        // ---------- HTML ----------
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">")
            .Append("<title>").Append(E(subject)).Append("</title></head>")
            .Append("<body style=\"margin:0;padding:0;background:#f3f4f6;font-family:Arial,Helvetica,sans-serif;color:").Append(Dark).Append("\">")
            // preview text in the inbox list
            .Append("<div style=\"display:none;max-height:0;overflow:hidden;opacity:0\">").Append(E(preheader)).Append("&#8199;&#65279;&#847;</div>")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#f3f4f6\"><tr><td align=\"center\" style=\"padding:24px 12px\">")
            .Append("<table role=\"presentation\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:600px;width:100%;background:#ffffff;border-radius:10px;overflow:hidden\">");

        // header: logo (or the name)
        html.Append("<tr><td style=\"background:").Append(Dark).Append(";padding:16px 24px\">");
        if (m.HasLogo)
            html.Append("<img src=\"cid:").Append(LogoContentId).Append("\" alt=\"").Append(E(issuerName))
                .Append("\" height=\"40\" style=\"display:block;height:40px;width:auto;max-width:220px;border:0\">");
        else html.Append("<span style=\"color:#ffffff;font-size:18px;font-weight:bold\">").Append(E(issuerName)).Append("</span>");
        html.Append("</td></tr>");

        // total on top
        html.Append("<tr><td style=\"padding:24px 24px 8px\">")
            .Append("<div style=\"font-size:15px;color:#374151\">").Append(E(lead)).Append("</div>");
        if (price is not null)
            html.Append("<div style=\"font-size:38px;font-weight:bold;line-height:1.2;padding-top:10px\">").Append(E(price)).Append("</div>");
        html.Append("<div style=\"font-size:14px;color:").Append(Muted).Append(";padding-top:4px\">")
            .Append(E(rideAt.ToString("dddd, d MMMM yyyy", c))).Append(" · ").Append(E(Time(rideAt))).Append("</div></td></tr>");

        // map
        if (m.HasMap)
            html.Append("<tr><td style=\"padding:16px 24px 0\"><img src=\"cid:").Append(MapContentId)
                .Append("\" width=\"552\" alt=\"").Append(E(T("Route driven"))).Append("\" style=\"display:block;width:100%;max-width:552px;height:auto;border-radius:8px;border:1px solid ").Append(Line).Append("\">")
                .Append(m.PlannedRoute ? $"<div style=\"font-size:12px;color:{Muted};padding-top:4px\">{E(T("Planned route (the car's track is not available)"))}</div>" : "")
                .Append("</td></tr>");

        // timeline: A pickup → stops → B destination
        html.Append("<tr><td style=\"padding:16px 24px 4px\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px\">");
        void Point(string mark, string color, string? time, string text, bool last)
        {
            html.Append("<tr><td width=\"28\" valign=\"top\" style=\"padding:0 10px 0 0\">")
                .Append("<div style=\"width:22px;height:22px;line-height:22px;border-radius:11px;background:").Append(color)
                .Append(";color:#ffffff;font-size:12px;font-weight:bold;text-align:center\">").Append(E(mark)).Append("</div>");
            if (!last) html.Append("<div style=\"width:2px;height:18px;background:#d1d5db;margin:2px 0 2px 10px\"></div>");
            html.Append("</td><td width=\"52\" valign=\"top\" style=\"padding:2px 8px 0 0;font-weight:bold;white-space:nowrap\">").Append(E(time))
                .Append("</td><td valign=\"top\" style=\"padding:2px 0 0\">").Append(E(text)).Append("</td></tr>");
        }
        var hasDestination = !string.IsNullOrEmpty(destination);
        Point("A", "#16a34a", m.PickedUpAt is { } pu ? Time(pu) : null, pickup, stops.Count == 0 && !hasDestination);
        for (var i = 0; i < stops.Count; i++) Point((i + 1).ToString(), "#7c3aed", null, stops[i], i == stops.Count - 1 && !hasDestination);
        if (hasDestination) Point("B", "#dc2626", m.CompletedAt is { } done ? Time(done) : null, destination, true);
        html.Append("</table>");
        if (stats.Length > 0) html.Append("<div style=\"font-size:13px;color:").Append(Muted).Append(";padding:10px 0 0 38px\">").Append(E(stats)).Append("</div>");
        html.Append("</td></tr>");

        // rating stars
        if (m.RatingLinks is { Count: RideRating.MaxStars } links)
        {
            html.Append("<tr><td align=\"center\" style=\"padding:20px 24px 8px\">")
                .Append("<div style=\"border:1px solid ").Append(Line).Append(";border-radius:8px;padding:16px 8px\">")
                .Append("<div style=\"font-size:16px;font-weight:bold\">").Append(E(T("How was your ride?"))).Append("</div><div style=\"padding:8px 0 4px\">");
            for (var i = 0; i < links.Count; i++)
                html.Append("<a href=\"").Append(E(links[i])).Append("\" title=\"").Append(i + 1)
                    .Append("\" style=\"font-size:34px;line-height:40px;color:#f59e0b;text-decoration:none;padding:0 4px\">&#9733;</a>");
            html.Append("</div><div style=\"font-size:12px;color:").Append(Muted).Append("\">").Append(E(T("Tap a star to rate the ride."))).Append("</div></div></td></tr>");
        }

        // ride details
        html.Append("<tr><td style=\"padding:16px 24px 0\"><div style=\"font-size:16px;font-weight:bold;padding-bottom:4px\">")
            .Append(E(T("Ride details"))).Append("</div><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px;border-collapse:collapse\">");
        foreach (var (label, value) in details)
            html.Append("<tr><td style=\"padding:7px 12px 7px 0;color:").Append(Muted).Append(";border-bottom:1px solid #f0f0f0;white-space:nowrap;width:40%\">")
                .Append(E(label)).Append("</td><td style=\"padding:7px 0;border-bottom:1px solid #f0f0f0\">").Append(E(value)).Append("</td></tr>");
        html.Append("</table></td></tr>");

        // fare block
        if (fare.Count > 0)
        {
            html.Append("<tr><td style=\"padding:16px 24px 0\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px;background:#f9fafb;border-radius:8px\">")
                .Append("<tr><td colspan=\"2\" style=\"padding:14px 16px 4px;font-size:16px;font-weight:bold\">").Append(E(T("Price"))).Append("</td></tr>");
            foreach (var (label, value, strong) in fare)
                html.Append("<tr><td style=\"padding:").Append(strong ? "10px 16px 6px;border-top:1px solid " + Line + ";font-weight:bold;font-size:16px" : "4px 16px;color:#374151")
                    .Append("\">").Append(E(label)).Append("</td><td align=\"right\" style=\"padding:")
                    .Append(strong ? "10px 16px 6px;border-top:1px solid " + Line + ";font-weight:bold;font-size:16px" : "4px 16px")
                    .Append("\">").Append(E(value)).Append("</td></tr>");
            if (paid is not null)
                html.Append("<tr><td colspan=\"2\" style=\"padding:4px 16px;color:").Append(Muted).Append("\">").Append(E(paid)).Append("</td></tr>");
            html.Append("<tr><td colspan=\"2\" style=\"padding:4px 16px 14px;font-size:13px;color:").Append(Muted).Append("\">")
                .Append(E(T("The price includes VAT.")));
            if (m.InvoiceNumber is not null) html.Append(' ').Append(E(Messages.T("Invoice {0} is attached.", lang, m.InvoiceNumber)));
            html.Append("</td></tr></table></td></tr>");
        }

        // help buttons
        if (buttons.Count > 0)
        {
            html.Append("<tr><td align=\"center\" style=\"padding:20px 24px 4px\">");
            foreach (var (label, href) in buttons)
                html.Append("<a href=\"").Append(E(href)).Append("\" style=\"display:inline-block;margin:4px;padding:10px 16px;border:1px solid #d1d5db;border-radius:20px;color:")
                    .Append(Dark).Append(";font-size:14px;text-decoration:none\">").Append(E(label)).Append("</a>");
            html.Append("</td></tr>");
        }

        html.Append("<tr><td style=\"padding:16px 24px 22px;font-size:14px\">").Append(E(T("Thank you for riding with us."))).Append("</td></tr>");

        // legal footer
        html.Append("<tr><td style=\"background:#f9fafb;padding:16px 24px;font-size:12px;color:").Append(Muted).Append(";line-height:1.6\">")
            .Append("<strong>").Append(E(issuerName)).Append("</strong>");
        if (address.Count > 0) html.Append("<br>").Append(E(string.Join(", ", address)));
        if (legal.Count > 0) html.Append("<br>").Append(E(string.Join(" · ", legal)));
        if (contact.Count > 0) html.Append("<br>").Append(string.Join(" · ", contact.Select(E)));
        if (!string.IsNullOrWhiteSpace(issuer.FooterText)) html.Append("<br>").Append(E(issuer.FooterText.Trim()).Replace("\n", "<br>"));
        html.Append("</td></tr></table></td></tr></table></body></html>");

        // ---------- text ----------
        var text = new StringBuilder();
        text.AppendLine(lead);
        if (price is not null) text.AppendLine($"{T("Total")}: {price}");
        text.AppendLine($"{rideAt.ToString("dddd, d MMMM yyyy", c)} · {Time(rideAt)}").AppendLine();
        text.AppendLine($"A {(m.PickedUpAt is { } a ? Time(a) + " " : "")}{pickup}");
        for (var i = 0; i < stops.Count; i++) text.AppendLine($"{i + 1} {stops[i]}");
        if (hasDestination) text.AppendLine($"B {(m.CompletedAt is { } b ? Time(b) + " " : "")}{destination}");
        if (stats.Length > 0) text.AppendLine(stats);
        if (m.RatingLinks is { Count: RideRating.MaxStars } textLinks)
            text.AppendLine().AppendLine(T("How was your ride?")).AppendLine(string.Join(Environment.NewLine,
                textLinks.Select((l, i) => $"{new string('*', i + 1)} {l}")));
        text.AppendLine().AppendLine(T("Ride details"));
        foreach (var (label, value) in details) text.AppendLine($"{label}: {value}");
        if (fare.Count > 0)
        {
            text.AppendLine().AppendLine(T("Price"));
            foreach (var (label, value, _) in fare) text.AppendLine($"{label}: {value}");
            if (paid is not null) text.AppendLine(paid);
            if (m.InvoiceNumber is not null) text.AppendLine(Messages.T("Invoice {0} is attached.", lang, m.InvoiceNumber));
        }
        text.AppendLine().AppendLine(T("Thank you for riding with us.")).AppendLine().AppendLine(issuerName);
        if (address.Count > 0) text.AppendLine(string.Join(", ", address));
        if (legal.Count > 0) text.AppendLine(string.Join(" · ", legal));
        if (contact.Count > 0) text.AppendLine(string.Join(" · ", contact));
        return (subject, html.ToString(), text.ToString());
    }

    private static string Mailto(string to, string subject) =>
        $"mailto:{to}?subject={Uri.EscapeDataString(subject)}";
}
