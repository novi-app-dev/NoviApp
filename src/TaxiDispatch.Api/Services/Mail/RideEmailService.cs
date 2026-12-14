using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Geo;
using TaxiDispatch.Api.Services.Invoicing;

namespace TaxiDispatch.Api.Services.Mail;

/// <summary>Who a ride-end email is for.</summary>
public enum RideEmailRecipient { Company, AppUser }

/// <summary>A ride-end email as the screens show it.</summary>
/// <param name="Automatic">True = queued when the ride was completed; false = a dispatcher sent it again.</param>
public record RideEmailDto(long Id, RideEmailStatus Status, string ToAddress, string Language, int Attempts, string? LastError,
    DateTime CreatedAt, DateTime? SentAt, DateTime NextAttemptAt, bool Automatic, string? CreatedBy, RideEmailRecipient Recipient);

/// <summary>
/// The ride-end email to the company and / or the ride's app user: ride summary, map of the driven route (the car's track from unit_positions, else the
/// planned OSRM route) and the ride's invoice as PDF (issued now when the ride has none). Rows are queued in ride_emails
/// when a ride is completed (<see cref="QueueAsync"/>) and sent by <see cref="RideEmailWorker"/>; a failed send is tried
/// again after 1, 5, 15 and 60 minutes, then marked failed. Works for live and archived rides (same id).
/// </summary>
public class RideEmailService(TaxiDbContext db, HistoryDbContext history, InvoiceService invoices, RouteMap map,
    OsrmClient osrm, ISmtpSender smtp, RideRatings ratings, IConfiguration config, ILogger<RideEmailService> log)
{
    /// <summary>Built-in mail language (System settings → Ride email can choose another).</summary>
    public const string DefaultLanguage = "sl";
    public const int MaxAttempts = 5;
    public static readonly TimeSpan[] RetryAfter =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)];

    /// <summary>Most track points drawn (a long ride is thinned out evenly).</summary>
    private const int MaxTrackPoints = 1500;

    public record SendResult(RideEmailDto? Email, string? Error, int Status = 400);

    private record Facts(long Id, RideStatus Status, int? CompanyId, string? CompanyName, string? PassengerName,
        string PickupAddress, decimal? PickupLat, decimal? PickupLng, List<RideStopDto> Stops,
        string? DestinationAddress, decimal? DestinationLat, decimal? DestinationLng,
        DateTime CreatedAt, DateTime? PickedUpAt, DateTime? CompletedAt, decimal? DistanceKm,
        string? Driver, string? DriverNumber, int? VehicleId, string? Registration, string? PaymentType,
        decimal? FinalPrice, decimal? FullPrice, decimal? DiscountAmount, decimal? DiscountPercent,
        decimal? VatPercent, decimal? VatAmount, string? MailLanguage, int? MobileUserId);

    /// <summary>
    /// Adds the emails of a ride being completed (saved with the caller's SaveChanges) when the setting is on: one for the
    /// company's email address and one for the app user's (active, unblocked); one mail when both have the same address.
    /// </summary>
    public static async Task<List<RideEmail>> QueueAsync(TaxiDbContext db, Ride r, CancellationToken ct = default)
    {
        var rows = new List<RideEmail>();
        if (r.CompanyId is null && r.MobileUserId is null || !await SettingsController.RideEmailEnabledAsync(db)) return rows;
        var language = r.MailLanguage ?? await SettingsController.RideEmailLanguageAsync(db, ct);
        var now = DateTime.UtcNow;
        var company = await AddressAsync(db, RideEmailRecipient.Company, r.CompanyId, r.MobileUserId, ct);
        var appUser = await AddressAsync(db, RideEmailRecipient.AppUser, r.CompanyId, r.MobileUserId, ct);
        if (company is not null)
            rows.Add(new RideEmail { RideId = r.Id, CompanyId = r.CompanyId, ToAddress = company });
        if (appUser is not null && !string.Equals(appUser, company, StringComparison.OrdinalIgnoreCase))
            rows.Add(new RideEmail { RideId = r.Id, MobileUserId = r.MobileUserId, ToAddress = appUser });
        foreach (var row in rows)
        {
            row.Language = language;
            row.NextAttemptAt = now;
            row.CreatedAt = now;
        }
        db.RideEmails.AddRange(rows);
        return rows;
    }

    /// <summary>The recipient's current email address (trimmed, clipped); null = none. App users must be active and unblocked.</summary>
    private static async Task<string?> AddressAsync(TaxiDbContext db, RideEmailRecipient to, int? companyId, int? mobileUserId,
        CancellationToken ct)
    {
        var email = to == RideEmailRecipient.Company
            ? companyId is null ? null : await db.Companies.Where(c => c.Id == companyId).Select(c => c.Email).FirstOrDefaultAsync(ct)
            : mobileUserId is null ? null : await db.MobileUsers.Where(m => m.Id == mobileUserId && m.Active && !m.Blocked)
                .Select(m => m.Email).FirstOrDefaultAsync(ct);
        return string.IsNullOrWhiteSpace(email) ? null : Clip(email.Trim(), 200);
    }

    /// <summary>"Send again" from the screens: a new row for the recipient's current address, sent right away.</summary>
    public async Task<SendResult> SendNowAsync(long rideId, int userId, RideEmailRecipient to = RideEmailRecipient.Company,
        CancellationToken ct = default)
    {
        if (!await smtp.EnabledAsync(ct)) return new(null, "Email sending is not set up on the server", 409);
        var f = await FactsAsync(rideId, ct);
        if (f is null) return new(null, "Ride not found", 404);
        if (f.Status != RideStatus.Completed) return new(null, "Only completed rides get the ride email");
        var forAppUser = to == RideEmailRecipient.AppUser;
        if (forAppUser ? f.MobileUserId is null : f.CompanyId is null)
            return new(null, forAppUser ? "The ride has no app user" : "The ride has no company");
        var email = await AddressAsync(db, to, f.CompanyId, f.MobileUserId, ct);
        if (email is null) return new(null, forAppUser ? "The ride's app user has no email address" : "The ride's company has no email address");

        var now = DateTime.UtcNow;
        var row = new RideEmail
        {
            RideId = rideId, CompanyId = forAppUser ? null : f.CompanyId, MobileUserId = forAppUser ? f.MobileUserId : null,
            ToAddress = email, Language = f.MailLanguage ?? await SettingsController.RideEmailLanguageAsync(db, ct), CreatedAt = now, CreatedById = userId,
            NextAttemptAt = now.AddMinutes(2), // sent below; the worker only picks it up if this attempt fails
        };
        db.RideEmails.Add(row);
        await db.SaveChangesAsync(ct);
        await SendAsync(row, f, ct);
        return new((await ListAsync(rideId, ct)).First(e => e.Id == row.Id), null);
    }

    /// <summary>The ride's emails, newest first.</summary>
    public async Task<List<RideEmailDto>> ListAsync(long rideId, CancellationToken ct = default) =>
        await db.RideEmails.AsNoTracking().Where(e => e.RideId == rideId).OrderByDescending(e => e.Id)
            .Select(e => new RideEmailDto(e.Id, e.Status, e.ToAddress, e.Language, e.Attempts, e.LastError, e.CreatedAt,
                e.SentAt, e.NextAttemptAt, e.CreatedById == null,
                db.Users.Where(u => u.Id == e.CreatedById).Select(u => u.FullName).FirstOrDefault(),
                e.MobileUserId != null ? RideEmailRecipient.AppUser : RideEmailRecipient.Company))
            .ToListAsync(ct);

    /// <summary>Sends the pending emails that are due (the worker calls this). Returns how many were tried.</summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        if (!await smtp.EnabledAsync(ct)) return 0;
        var now = DateTime.UtcNow;
        var due = await db.RideEmails.Where(e => e.Status == RideEmailStatus.Pending && e.NextAttemptAt <= now)
            .OrderBy(e => e.NextAttemptAt).Take(20).ToListAsync(ct);
        foreach (var row in due) await SendAsync(row, null, ct);
        return due.Count;
    }

    private async Task SendAsync(RideEmail row, Facts? facts, CancellationToken ct)
    {
        row.Attempts++;
        try
        {
            facts ??= await FactsAsync(row.RideId, ct) ?? throw new PermanentMailException("The ride no longer exists");
            var mail = await BuildAsync(row, facts, ct);
            await smtp.SendAsync(mail, ct);
            row.Status = RideEmailStatus.Sent;
            row.SentAt = DateTime.UtcNow;
            row.LastError = null;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            row.LastError = Clip(e.Message, RideEmail.MaxErrorLength);
            if (e is PermanentMailException || row.Attempts >= MaxAttempts) row.Status = RideEmailStatus.Failed;
            else row.NextAttemptAt = DateTime.UtcNow + RetryAfter[Math.Min(row.Attempts, RetryAfter.Length) - 1];
            log.LogWarning(e, "Ride email {EmailId} for ride {RideId} to {To} failed (try {Attempt})",
                row.Id, row.RideId, row.ToAddress, row.Attempts);
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<OutgoingMail> BuildAsync(RideEmail row, Facts f, CancellationToken ct)
    {
        var lang = Languages.IsSupported(row.Language) ? row.Language : DefaultLanguage;
        var settings = await db.InvoiceSetup.AsNoTracking().FirstOrDefaultAsync(ct) ?? new InvoiceSettings();
        var attachments = new List<MailAttachment>();

        // the ride's invoice (issued now when it has none); without one the mail still goes
        string? invoiceNumber = null;
        if (f.FinalPrice is not null)
        {
            var userId = row.CreatedById ?? await AdminIdAsync(ct);
            var issued = userId is null ? null : await invoices.IssueAsync(f.Id, userId.Value, ct);
            if (issued?.Invoice is { } invoice)
            {
                row.InvoiceId = invoice.Id;
                invoiceNumber = invoice.Number;
                attachments.Add(new($"{Messages.T("Invoice", lang)}-{invoice.Number}.pdf", "application/pdf",
                    await invoices.PdfAsync(invoice, lang, ct)));
            }
            else log.LogWarning("Ride email for ride {RideId} goes without an invoice: {Error}", f.Id, issued?.Error ?? "no admin user");
        }

        // map of the route; a picture that can't be made must not stop the mail
        byte[]? png = null;
        var planned = false;
        try
        {
            if (await MapInputAsync(f, ct) is { } input)
            {
                planned = input.Planned;
                png = await map.RenderAsync(input, ct);
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(e, "Route map for ride {RideId} could not be drawn", f.Id);
        }
        if (png is not null) attachments.Insert(0, new("route.png", "image/png", png, RideEmailTemplate.MapContentId));
        var hasLogo = settings.Logo is { Length: > 0 };
        if (hasLogo)
            attachments.Insert(0, new(settings.LogoContentType == "image/jpeg" ? "logo.jpg" : "logo.png",
                settings.LogoContentType ?? "image/png", settings.Logo!, RideEmailTemplate.LogoContentId));

        // greeting: the app user's first name, else the passenger's
        var greet = row.MobileUserId is { } mu
            ? await db.MobileUsers.Where(u => u.Id == mu).Select(u => u.Name).FirstOrDefaultAsync(ct)
            : null;
        greet ??= f.PassengerName?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        // rating stars (only with App:PublicUrl; a row always has its id here)
        var links = ratings.PublicUrl is null || row.Id == 0 ? null
            : Enumerable.Range(1, RideRating.MaxStars).Select(n => ratings.Link(row.Id, n, lang)!).ToList();

        var content = new RideMailContent(f.Id, f.CompanyName, f.PassengerName, f.PickupAddress,
            f.Stops.Select(s => s.Address).ToList(), f.DestinationAddress,
            ToLocal(f.CreatedAt), f.PickedUpAt is { } p ? ToLocal(p) : null, f.CompletedAt is { } c ? ToLocal(c) : null,
            f.DistanceKm, f.Driver, f.DriverNumber, f.Registration, f.PaymentType,
            f.FinalPrice, f.FullPrice, f.DiscountAmount, f.DiscountPercent, f.VatPercent, f.VatAmount,
            invoiceNumber, png is not null, planned, settings, ForAppUser: row.MobileUserId is not null,
            GreetName: greet, RatingLinks: links, HasLogo: hasLogo);
        var (subject, html, text) = RideEmailTemplate.Build(content, lang);
        return new OutgoingMail([row.ToAddress], subject, html, text, attachments, settings.IssuerName, settings.Email);
    }

    /// <summary>Track of the car while the passenger was in it; else the planned route through the stops (dashed).</summary>
    private async Task<RouteMapInput?> MapInputAsync(Facts f, CancellationToken ct)
    {
        static MapPoint? P(decimal? lat, decimal? lng) => lat is { } a && lng is { } b ? new((double)a, (double)b) : null;
        var pickup = P(f.PickupLat, f.PickupLng);
        var destination = P(f.DestinationLat, f.DestinationLng);
        var stops = f.Stops.Select(s => P(s.Lat, s.Lng)).OfType<MapPoint>().ToList();

        var line = await TrackAsync(f, ct);
        var planned = line.Count < 2;
        if (planned)
        {
            var points = new[] { pickup }.Concat(stops).Append(destination).OfType<MapPoint>().ToList();
            var route = pickup is not null && destination is not null
                ? await osrm.RouteAsync(points.Select(x => new GeoPoint(x.Lat, x.Lng)).ToList(), shape: true, ct)
                : null;
            line = route?.Shape is { Count: >= 2 } shape ? shape.Select(s => new MapPoint(s[0], s[1])).ToList() : points;
        }
        return line.Count == 0 ? null : new RouteMapInput(line, planned, pickup, stops, destination);
    }

    private async Task<List<MapPoint>> TrackAsync(Facts f, CancellationToken ct)
    {
        if (f is not { VehicleId: { } vehicleId, PickedUpAt: { } from, CompletedAt: { } to } || to - from > TimeSpan.FromHours(8))
            return [];
        var title = await db.Vehicles.Where(v => v.Id == vehicleId).Select(v => v.VehicleNumber).FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(title)) return [];
        var start = from.AddSeconds(-30);
        var end = to.AddSeconds(30);
        var points = await db.UnitPositions.AsNoTracking()
            .Where(p => p.UnitTitle == title && p.RecordedAt >= start && p.RecordedAt <= end)
            .OrderBy(p => p.RecordedAt).Select(p => new MapPoint((double)p.Lat, (double)p.Lng)).ToListAsync(ct);
        if (points.Count <= MaxTrackPoints) return points;
        var step = (double)points.Count / MaxTrackPoints;
        return Enumerable.Range(0, MaxTrackPoints).Select(i => points[(int)(i * step)]).Append(points[^1]).ToList();
    }

    private async Task<Facts?> FactsAsync(long rideId, CancellationToken ct)
    {
        var live = await db.Rides.AsNoTracking().Where(r => r.Id == rideId)
            .Select(r => new Facts(r.Id, r.Status, r.CompanyId, r.Company != null ? r.Company.Name : null, r.PassengerName,
                r.PickupAddress, r.PickupLat, r.PickupLng,
                r.Stops.OrderBy(s => s.Position).Select(s => new RideStopDto(s.Address, s.Lat, s.Lng)).ToList(),
                r.DestinationAddress, r.DestinationLat, r.DestinationLng,
                r.CreatedAt, r.PickedUpAt, r.CompletedAt, r.FinalDistanceKm ?? r.RouteDistanceKm,
                r.Driver != null ? r.Driver.Name + " " + r.Driver.Surname : null, r.Driver != null ? r.Driver.DriverNumber : null,
                r.VehicleId, r.Vehicle != null ? r.Vehicle.Registration : null, r.PaymentType != null ? r.PaymentType.Name : null,
                r.FinalPrice, r.FullPrice, r.DiscountAmount, r.DiscountPercent, r.VatPercent, r.VatAmount, r.MailLanguage, r.MobileUserId))
            .FirstOrDefaultAsync(ct);
        if (live is not null) return live;
        var h = await history.Rides.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rideId, ct);
        return h is null ? null : new Facts(h.Id, h.Status, h.CompanyId, h.CompanyName, h.PassengerName,
            h.PickupAddress, h.PickupLat, h.PickupLng, h.Stops.Select(s => new RideStopDto(s, null, null)).ToList(),
            h.DestinationAddress, h.DestinationLat, h.DestinationLng,
            h.CreatedAt, h.PickedUpAt, h.CompletedAt, h.FinalDistanceKm ?? h.RouteDistanceKm,
            h.DriverName, h.DriverNumber, h.VehicleId, h.VehicleRegistration, h.PaymentTypeName,
            h.FinalPrice, h.FullPrice, h.DiscountAmount, h.DiscountPercent, h.VatPercent, h.VatAmount, h.MailLanguage, h.MobileUserId);
    }

    /// <summary>Who issues the invoice of an automatic mail: the first active administrator.</summary>
    private async Task<int?> AdminIdAsync(CancellationToken ct) =>
        await db.Users.Where(u => u.Role.Name == Roles.Administrator && u.DisabledAt == null)
            .OrderBy(u => u.Id).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);

    private DateTime ToLocal(DateTime utc)
    {
        var tz = config["Stats:TimeZone"] is { Length: > 0 } name ? name : "Europe/Ljubljana";
        return TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var zone)
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)
            : utc;
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}

/// <summary>Sends the queued ride-end emails every 15 s (RideEmail:Worker = false turns it off, e.g. in tests).</summary>
public class RideEmailWorker(IServiceScopeFactory scopes, IConfiguration config, ISmtpSender smtp, ILogger<RideEmailWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("RideEmail:Worker", true)) return;
        if (!await smtp.EnabledAsync(ct)) log.LogWarning("No mail server (System settings or Smtp:Host): ride emails are queued but not sent");
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<RideEmailService>().SendDueAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Sending ride emails failed");
            }
        }
    }
}
