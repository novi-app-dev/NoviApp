using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Partner portal (/dispatch/partner). Everything is filtered by the logged-in user's company, read from the database on
/// every request (so the admin's changes apply at once):
/// Internal partner (driver firm) = its cars on the map, drivers, vehicles, and — when the user "may see rides" — the
/// rides driven by its drivers. External partner (hotel...) = its company's rides; orders (company defaults for tariff,
/// payment, discount), edits while ordered, cancels while ordered / assigned.
/// </summary>
[Route("api/partner")]
public class PartnerController(TaxiDbContext db, HistoryDbContext history, RideEditor editor, UnitTracker tracker,
    CompanyStatements statements, Services.Invoicing.InvoiceService invoices,
    DispatchNotifier notify, RideOfferService offers) : ApiControllerBase(db)
{
    private record PartnerUser(int UserId, string Role, int CompanyId, CompanyType CompanyType, bool CanSeeRides);

    private async Task<PartnerUser?> PartnerAsync() =>
        await Db.Users.Where(u => u.Id == ActingUserId && u.DisabledAt == null && u.CompanyId != null)
            .Select(u => new PartnerUser(u.Id, u.Role.Name, u.CompanyId!.Value, u.Company!.CompanyType, u.PartnerCanSeeRides))
            .FirstOrDefaultAsync() is { } p && Roles.PartnerCompanyType(p.Role) == p.CompanyType ? p : null;

    private ObjectResult NoCompany() =>
        Problem(statusCode: StatusCodes.Status403Forbidden, title: "Your account is not linked to a company");

    /// <summary>The portal's header and what the user may do.</summary>
    [Authorize(Policy = Policies.Partner)]
    [HttpGet("me")]
    public async Task<ActionResult<PartnerMe>> Me()
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        var company = await Db.Companies.Where(c => c.Id == p.CompanyId)
            .Select(c => new { c.Name, c.Address, c.Email, Categories = c.Categories.Select(cc => cc.CategoryId).ToList() }).FirstAsync();
        var canSeeRides = p.Role == Roles.ExternalPartner || p.CanSeeRides;
        return new PartnerMe(p.Role, p.CompanyId, company.Name, p.CompanyType, canSeeRides,
            p.Role == Roles.ExternalPartner, company.Address, company.Categories, !string.IsNullOrWhiteSpace(company.Email),
            await SettingsController.RideEmailLanguageAsync(Db));
    }

    // ---- internal partner: own cars, drivers, vehicles ----

    [Authorize(Policy = Policies.InternalPartner)]
    [HttpGet("drivers")]
    public async Task<ActionResult<List<PartnerDriverDto>>> Drivers()
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        return await Db.Drivers.AsNoTracking().Where(d => d.CompanyId == p.CompanyId)
            .OrderBy(d => d.Surname).ThenBy(d => d.Name)
            .Select(d => new PartnerDriverDto(d.Id, d.Name, d.Surname, d.DriverNumber, d.Phone, d.Email, d.Blocked, d.Active,
                d.DefaultVehicleId, d.DefaultVehicle!.Registration, d.DefaultVehicle!.VehicleNumber))
            .ToListAsync();
    }

    /// <summary>The company's vehicles plus the default vehicles of its drivers (imported vehicles have no company).</summary>
    [Authorize(Policy = Policies.InternalPartner)]
    [HttpGet("vehicles")]
    public async Task<ActionResult<List<PartnerVehicleDto>>> Vehicles()
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        return await Db.Vehicles.AsNoTracking()
            .Where(v => v.CompanyId == p.CompanyId
                || Db.Drivers.Any(d => d.CompanyId == p.CompanyId && d.DefaultVehicleId == v.Id))
            .OrderBy(v => v.VehicleNumber).ThenBy(v => v.Registration)
            .Select(v => new PartnerVehicleDto(v.Id, v.Registration, v.VehicleNumber, v.Make, v.Model, v.Color, v.Year,
                v.Seats, v.Blocked, v.Active))
            .ToListAsync();
    }

    /// <summary>The company's cars from the live feed: its vehicles, or cars driven by its drivers. Ride details only when the user may see rides.</summary>
    [Authorize(Policy = Policies.InternalPartner)]
    [HttpGet("units")]
    public async Task<ActionResult<UnitsResponse>> Units(CancellationToken ct)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        var snap = tracker.Current;
        var vehicleIds = (await Db.Vehicles.Where(v => v.CompanyId == p.CompanyId).Select(v => v.Id).ToListAsync(ct)).ToHashSet();
        var driverIds = (await Db.Drivers.Where(d => d.CompanyId == p.CompanyId).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var units = (await UnitMatcher.MatchAsync(Db, snap.Units, ct))
            .Where(m => (m.Vehicle is not null && vehicleIds.Contains(m.Vehicle.Id)) || m.Drivers.Any(d => driverIds.Contains(d.Driver.Id)))
            .Select(m => new UnitDto(m.Unit.FeedId, m.Unit.Title, m.Unit.Lat, m.Unit.Lng, m.Unit.Heading, m.Unit.Status,
                UnitStatuses.Name(m.Unit.Status), m.Vehicle, m.Drivers.Select(d => d.Driver).ToList(),
                p.CanSeeRides ? m.Ride : null, []))
            .OrderBy(u => u.Title.Length).ThenBy(u => u.Title).ToList();
        return new UnitsResponse(snap.FeedOk, snap.FetchedAt, snap.FailingSince, units);
    }

    // ---- rides (external: the company's; internal: driven by the company's drivers, when allowed) ----

    /// <summary>
    /// open = true: the open rides (ordered … picked up), by pickup time. Otherwise rides by ride time (pickup, else order
    /// time) between from and to (default the last 30 days up to 60 days ahead, at most about a year), newest first, archived rides included.
    /// </summary>
    [Authorize(Policy = Policies.Partner)]
    [HttpGet("rides")]
    public async Task<ActionResult<PagedResult<PartnerRideDto>>> Rides(bool open, DateTime? from, DateTime? to,
        RideStatus? status, string? search, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        if (p.Role == Roles.InternalPartner && !p.CanSeeRides)
            return Problem(statusCode: StatusCodes.Status403Forbidden, title: "You may not see rides");
        pageSize = Math.Clamp(pageSize, 1, 200);
        page = Math.Max(page, 1);
        var internalPartner = p.Role == Roles.InternalPartner;

        var main = Db.Rides.AsNoTracking();
        main = internalPartner ? main.Where(r => r.Driver!.CompanyId == p.CompanyId) : main.Where(r => r.CompanyId == p.CompanyId);
        if (open)
        {
            var openRides = await main.Where(r => Ride.OpenStatuses.Contains(r.Status)).OrderBy(r => r.PickupAt ?? r.CreatedAt)
                .Select(PartnerRideDto.Projection).ToListAsync(ct);
            return new PagedResult<PartnerRideDto>(Hide(openRides, internalPartner), openRides.Count, 1, openRides.Count);
        }

        if (await RangeAsync(p, from, to, status, search, ct) is not { } range) return BadRange();
        var (m, arch) = range;
        main = m;

        // merge both databases: enough rows from each for the page, newest first
        var take = page * pageSize;
        var fromMain = await main.OrderByDescending(r => r.PickupAt ?? r.CreatedAt).ThenByDescending(r => r.Id).Take(take)
            .Select(PartnerRideDto.Projection).ToListAsync(ct);
        var fromArchive = (await arch.OrderByDescending(r => r.RideAt).ThenByDescending(r => r.Id).Take(take).ToListAsync(ct))
            .Select(PartnerRideDto.FromHistory);
        var total = await main.CountAsync(ct) + await arch.CountAsync(ct);
        var items = fromMain.Concat(fromArchive)
            .OrderByDescending(r => r.PickupAt ?? r.CreatedAt).ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return new PagedResult<PartnerRideDto>(Hide(items, internalPartner), total, page, pageSize);
    }

    /// <summary>Sums of the completed rides in the list (same filters as rides); commission for driver firms only.</summary>
    [Authorize(Policy = Policies.Partner)]
    [HttpGet("rides/report/totals")]
    public async Task<ActionResult<Services.Reports.RideReportTotals>> RideTotals(DateTime? from, DateTime? to,
        RideStatus? status, string? search, CancellationToken ct = default)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        if (p.Role == Roles.InternalPartner && !p.CanSeeRides)
            return Problem(statusCode: StatusCodes.Status403Forbidden, title: "You may not see rides");
        if (await RangeAsync(p, from, to, status, search, ct) is not { } range) return BadRange();
        var (main, arch) = range;
        return await Services.Reports.RideReport.TotalsAsync(main, arch, p.Role == Roles.InternalPartner, ct);
    }

    /// <summary>The list as Excel or PDF (format = xlsx | pdf), at most RideReport.MaxRows rides.</summary>
    [Authorize(Policy = Policies.Partner)]
    [HttpGet("rides/report/{format:regex(^(xlsx|pdf)$)}")]
    public async Task<IActionResult> RideFile(string format, [FromServices] IConfiguration config, DateTime? from,
        DateTime? to, RideStatus? status, string? search, CancellationToken ct = default)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        if (p.Role == Roles.InternalPartner && !p.CanSeeRides)
            return Problem(statusCode: StatusCodes.Status403Forbidden, title: "You may not see rides");
        if (await RangeAsync(p, from, to, status, search, ct) is not { } range) return BadRange();
        var (main, arch) = range;
        var company = await Db.Companies.Where(c => c.Id == p.CompanyId).Select(c => c.Name).FirstOrDefaultAsync(ct);
        return await RidesController.ReportFileAsync(this, format, main, arch, p.Role == Roles.InternalPartner,
            from ?? DateTime.UtcNow.AddDays(-30), to ?? DateTime.UtcNow.AddDays(60), config, ct, company);
    }

    private ObjectResult BadRange() =>
        Problem(statusCode: 400, title: "from and to are required, to after from, at most one year apart");

    /// <summary>
    /// The partner's rides in both databases by ride time (default the last 30 days up to 60 days ahead), filtered;
    /// null = bad range.
    /// </summary>
    private async Task<(IQueryable<Ride> Main, IQueryable<Entities.History.RideHistory> Arch)?> RangeAsync(
        PartnerUser p, DateTime? from, DateTime? to, RideStatus? status, string? search, CancellationToken ct)
    {
        var internalPartner = p.Role == Roles.InternalPartner;
        var end = (to ?? DateTime.UtcNow.AddDays(60)).ToUniversalTime();
        var start = (from ?? DateTime.UtcNow.AddDays(-30)).ToUniversalTime();
        if (end <= start || end > start.AddYears(1) + TimeSpan.FromDays(61)) return null;

        var main = Db.Rides.AsNoTracking();
        main = internalPartner ? main.Where(r => r.Driver!.CompanyId == p.CompanyId) : main.Where(r => r.CompanyId == p.CompanyId);
        main = main.Where(r => (r.PickupAt ?? r.CreatedAt) >= start && (r.PickupAt ?? r.CreatedAt) < end);
        if (status is not null) main = main.Where(r => r.Status == status);
        var arch = history.Rides.AsNoTracking().Where(r => r.RideAt >= start && r.RideAt < end);
        if (internalPartner)
        {
            var driverIds = await Db.Drivers.Where(d => d.CompanyId == p.CompanyId).Select(d => (int?)d.Id).ToListAsync(ct);
            arch = arch.Where(r => driverIds.Contains(r.DriverId));
        }
        else arch = arch.Where(r => r.CompanyId == p.CompanyId);
        if (status is not null) arch = arch.Where(r => r.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            if (long.TryParse(s.TrimStart('#'), out var rideId))
            {
                main = main.Where(r => r.Id == rideId);
                arch = arch.Where(r => r.Id == rideId);
            }
            else
            {
                var like = SearchText.Like(s);
                main = main.Where(r => EF.Functions.ILike(r.PickupAddress, like, "\\")
                    || EF.Functions.ILike(r.DestinationAddress ?? "", like, "\\")
                    || EF.Functions.ILike(r.PassengerName ?? "", like, "\\")
                    || EF.Functions.ILike(r.Note ?? "", like, "\\")
                    || (r.Driver != null && EF.Functions.ILike(r.Driver.Name + " " + r.Driver.Surname, like, "\\")));
                arch = arch.Where(r => EF.Functions.ILike(r.PickupAddress, like, "\\")
                    || EF.Functions.ILike(r.DestinationAddress ?? "", like, "\\")
                    || EF.Functions.ILike(r.PassengerName ?? "", like, "\\")
                    || EF.Functions.ILike(r.Note ?? "", like, "\\")
                    || EF.Functions.ILike(r.DriverName ?? "", like, "\\"));
            }
        }
        return (main, arch);
    }

    /// <summary>A driver firm sees who drove, not the passenger's phone number; a customer company never sees the commission.</summary>
    private static List<PartnerRideDto> Hide(List<PartnerRideDto> rides, bool internalPartner) =>
        rides.Select(r => Hide(r, internalPartner)).ToList();

    private static PartnerRideDto Hide(PartnerRideDto r, bool internalPartner) => internalPartner
        ? r with { PassengerPhone = null }
        : r with { CommissionPercent = null, CommissionAmount = null, DriverMonthlyPayment = null };

    // ---- external partner: order, edit, cancel ----

    /// <summary>Special requests the order form offers (driver + vehicle categories).</summary>
    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpGet("categories")]
    public async Task<List<CategoryDto>> Categories() =>
        await Db.Categories.AsNoTracking().OrderBy(c => c.TypeId).ThenBy(c => c.Name).Select(CategoryDto.Projection).ToListAsync();

    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpGet("rides/{id:long}")]
    public async Task<ActionResult<PartnerRideDto>> Get(long id)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        return await Db.Rides.AsNoTracking().Where(r => r.Id == id && r.CompanyId == p.CompanyId)
            .Select(PartnerRideDto.Projection).FirstOrDefaultAsync() is { } dto ? Hide(dto, false) : NotFound();
    }

    /// <summary>New order for the company: tariff, payment type, discount and signature always from the company; source = web.</summary>
    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpPost("rides")]
    public async Task<ActionResult<PartnerRideDto>> Create(PartnerRideRequest req)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        var r = new Ride { CreatedById = p.UserId, CreatedAt = DateTime.UtcNow };
        if (await editor.ApplyAsync(r, req.ToRideRequest(p.CompanyId, clientId: null, RideSource.Web), isNew: true, p.UserId)
            is { } error) return Problem(statusCode: 400, title: error);
        Db.Rides.Add(r);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return CreatedAtAction(nameof(Get), new { id = r.Id }, (await Get(r.Id)).Value);
    }

    /// <summary>Changes a ride of the company while no car has been sent yet (ordered); later only by phone.</summary>
    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpPut("rides/{id:long}")]
    public async Task<IActionResult> Update(long id, PartnerRideRequest req)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        var r = await Db.Rides.Include(x => x.Categories).Include(x => x.Stops)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == p.CompanyId);
        if (r is null) return NotFound();
        if (r.Status != RideStatus.Ordered)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Ride can no longer be changed online, please call");
        if (await editor.ApplyAsync(r, req.ToRideRequest(p.CompanyId, r.ClientId, r.Source), isNew: false, p.UserId)
            is { } error) return Problem(statusCode: 400, title: error);
        r.UpdatedById = p.UserId;
        r.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    /// <summary>Cancels a ride of the company while ordered or a car is on the way (not once the passenger is in the car).</summary>
    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpPost("rides/{id:long}/cancel")]
    public async Task<IActionResult> Cancel(long id, CancelRideRequest req)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        var r = await Db.Rides.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == p.CompanyId);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Ordered or RideStatus.Assigning or RideStatus.Assigned))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: $"A ride with status {SnakeCaseEnumConverter<RideStatus>.ToDb(r.Status)} can't be cancelled");
        r.Status = RideStatus.Cancelled;
        r.CancelledAt = DateTime.UtcNow;
        r.CancelledById = p.UserId;
        r.CancelReason = req.Reason;
        var withdrawn = await offers.CloseAsync(r.Id, OfferAnswer.Withdrawn);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        await offers.NotifyAsync(withdrawn);
        return NoContent();
    }

    // ---- external partner: monthly statements ("invoices" page; the real invoices come from the accounting program) ----

    /// <summary>The company's months with completed rides, newest first: the last 24 months and the running one.</summary>
    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpGet("statements")]
    public async Task<ActionResult<List<StatementMonth>>> Statements(CancellationToken ct)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        return await statements.MonthsAsync(p.CompanyId, 24, ct);
    }

    /// <summary>One month's statement of the company (month = yyyy-MM).</summary>
    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpGet("statements/{month}")]
    public async Task<ActionResult<Statement>> Statement(string month, CancellationToken ct)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        if (StatementsController.ParseMonth(month) is not (int y, int m)) return Problem(statusCode: 400, title: "month must be yyyy-MM");
        return await statements.CompanyAsync(p.CompanyId, y, m, ct) is { } s ? s : NotFound();
    }

    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpGet("statements/{month}/xlsx")]
    public async Task<IActionResult> StatementExcel(string month, CancellationToken ct)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        if (StatementsController.ParseMonth(month) is not (int y, int m)) return Problem(statusCode: 400, title: "month must be yyyy-MM");
        if (await statements.CompanyAsync(p.CompanyId, y, m, ct) is not { } s) return NotFound();
        return File(CompanyStatements.Excel(s, Languages.FromRequest(HttpContext)), StatementsController.XlsxType,
            $"statement-{StatementsController.FileName(s.Company.Name)}-{y}-{m:00}.xlsx");
    }

    /// <summary>Invoice of the company's completed ride (issued now when it has none yet).</summary>
    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpPost("rides/{id:long}/invoice")]
    public async Task<ActionResult<InvoiceDto>> Invoice(long id, CancellationToken ct)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        var (found, companyId) = await invoices.RideCompanyAsync(id, ct);
        if (!found || companyId != p.CompanyId) return NotFound();
        var r = await invoices.IssueAsync(id, p.UserId, ct);
        return r.Invoice is { } i ? InvoiceDto.From(i) : Problem(statusCode: r.Status, title: r.Error);
    }

    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpGet("invoices/{id:int}/pdf")]
    public async Task<IActionResult> InvoicePdf(int id, CancellationToken ct)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        if (await Db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == p.CompanyId, ct) is not { } invoice)
            return NotFound();
        return File(await invoices.PdfAsync(invoice, Languages.FromRequest(HttpContext), ct), InvoicesController.PdfType,
            InvoicesController.FileName(invoice));
    }

    /// <summary>Route and price with the company's tariff and discount, for the order form.</summary>
    [Authorize(Policy = Policies.ExternalPartner)]
    [HttpPost("estimate")]
    public async Task<ActionResult<EstimateResult>> Estimate(PartnerEstimateRequest req, CancellationToken ct)
    {
        if (await PartnerAsync() is not { } p) return NoCompany();
        var (result, error) = await editor.EstimateAsync(new EstimateRequest(req.PickupLat, req.PickupLng,
            req.DestinationLat, req.DestinationLng, TariffId: null, CompanyId: p.CompanyId, ClientId: null, req.Stops), ct);
        return result is null ? Problem(statusCode: 400, title: error) : result;
    }
}

/// <param name="CanSeeRides">External partner always; internal partner when the admin allowed it.</param>
/// <param name="CanOrder">External partners order, edit and cancel rides.</param>
/// <param name="CategoryIds">The company's default special requests (preticked in the order form).</param>
/// <param name="CompanyHasEmail">The company gets the ride-end email (its orders can choose the language).</param>
/// <param name="MailLanguage">Preselected ride email language (System settings; default sl).</param>
public record PartnerMe(string Role, int CompanyId, string Company, CompanyType CompanyType, bool CanSeeRides, bool CanOrder,
    string? CompanyAddress, List<int> CategoryIds, bool CompanyHasEmail, string MailLanguage);

public record PartnerDriverDto(int Id, string Name, string Surname, string? DriverNumber, string Phone, string? Email,
    bool Blocked, bool Active, int? DefaultVehicleId, string? DefaultVehicle, string? DefaultVehicleNumber);

public record PartnerVehicleDto(int Id, string Registration, string? VehicleNumber, string Make, string Model, string? Color,
    short? Year, short Seats, bool Blocked, bool Active);

/// <summary>A ride as partners see it (no commission, tariff internals or call data). Archived = from the history database.</summary>
public record PartnerRideDto(
    long Id, RideStatus Status, RideSource Source, bool Archived, DateTime CreatedAt, string? OrderedBy,
    DateTime? PickupAt, int? PrebookAlertMinutes,
    string PickupAddress, decimal? PickupLat, decimal? PickupLng,
    string? DestinationAddress, decimal? DestinationLat, decimal? DestinationLng, List<RideStopDto> Stops,
    string? PassengerName, string? PassengerPhone, short Passengers, string? Note,
    string? Driver, string? DriverNumber, string? Vehicle,
    DateTime? AssignedAt, DateTime? PickedUpAt, DateTime? CompletedAt, DateTime? CancelledAt, string? CancelReason,
    decimal? RouteDistanceKm, decimal? EstimatedPriceMin, decimal? EstimatedPriceMax, decimal? FinalPrice,
    List<int> CategoryIds, List<string> SpecialRequests)
{
    public static readonly System.Linq.Expressions.Expression<Func<Ride, PartnerRideDto>> Projection =
        r => new PartnerRideDto(r.Id, r.Status, r.Source, false, r.CreatedAt, null,
            r.PickupAt, r.PrebookAlertMinutes,
            r.PickupAddress, r.PickupLat, r.PickupLng,
            r.DestinationAddress, r.DestinationLat, r.DestinationLng,
            r.Stops.OrderBy(s => s.Position).Select(s => new RideStopDto(s.Address, s.Lat, s.Lng)).ToList(),
            r.PassengerName, r.PassengerPhone, r.Passengers, r.Note,
            r.Driver == null ? null : r.Driver.Name + " " + r.Driver.Surname, r.Driver!.DriverNumber, r.Vehicle!.Registration,
            r.AssignedAt, r.PickedUpAt, r.CompletedAt, r.CancelledAt, r.CancelReason,
            r.RouteDistanceKm, r.EstimatedPriceMin, r.EstimatedPriceMax, r.FinalPrice,
            r.Categories.Select(c => c.CategoryId).ToList(),
            r.Categories.Select(c => c.Category.Name).ToList())
        {
            FullPrice = r.FullPrice, DiscountAmount = r.DiscountAmount, VatPercent = r.VatPercent, VatAmount = r.VatAmount,
            NetPrice = r.NetPrice, CommissionPercent = r.CommissionPercent, CommissionAmount = r.CommissionAmount,
            DriverMonthlyPayment = r.DriverMonthlyPayment, MailLanguage = r.MailLanguage,
        };

    /// <summary>Price breakdown of a completed ride. Commission only for driver firms (cleared for customers by Hide).</summary>
    public decimal? FullPrice { get; init; }
    public decimal? DiscountAmount { get; init; }
    public decimal? VatPercent { get; init; }
    public decimal? VatAmount { get; init; }
    public decimal? NetPrice { get; init; }
    public decimal? CommissionPercent { get; init; }
    public decimal? CommissionAmount { get; init; }
    public bool? DriverMonthlyPayment { get; init; }

    /// <summary>Language of the ride-end email (en, sl, de, sr; null = Slovenian).</summary>
    public string? MailLanguage { get; init; }

    public static PartnerRideDto FromHistory(Entities.History.RideHistory r) =>
        new(r.Id, r.Status, r.Source, true, r.CreatedAt, r.CreatedByName,
            r.PickupAt, null,
            r.PickupAddress, r.PickupLat, r.PickupLng,
            r.DestinationAddress, r.DestinationLat, r.DestinationLng,
            r.Stops.Select(s => new RideStopDto(s, null, null)).ToList(),
            r.PassengerName, r.PassengerPhone, r.Passengers, r.Note,
            r.DriverName, r.DriverNumber, r.VehicleRegistration,
            r.AssignedAt, r.PickedUpAt, r.CompletedAt, r.CancelledAt, r.CancelReason,
            r.RouteDistanceKm, r.EstimatedPriceMin, r.EstimatedPriceMax, r.FinalPrice,
            [], [.. r.SpecialRequests])
        {
            FullPrice = r.FullPrice, DiscountAmount = r.DiscountAmount, VatPercent = r.VatPercent, VatAmount = r.VatAmount,
            NetPrice = r.NetPrice, CommissionPercent = r.CommissionPercent, CommissionAmount = r.CommissionAmount,
            DriverMonthlyPayment = r.DriverMonthlyPayment, MailLanguage = r.MailLanguage,
        };
}

/// <summary>What a partner may set on an order; the rest (company, tariff, payment, discount) comes from the company.</summary>
public record PartnerRideRequest(
    [Required, MaxLength(300)] string PickupAddress,
    [Range(-90, 90)] decimal? PickupLat,
    [Range(-180, 180)] decimal? PickupLng,
    [MaxLength(300)] string? DestinationAddress,
    [Range(-90, 90)] decimal? DestinationLat,
    [Range(-180, 180)] decimal? DestinationLng,
    DateTime? PickupAt,
    [MaxLength(200)] string? PassengerName,
    [MaxLength(30)] string? PassengerPhone,
    [Range(1, 20)] short? Passengers,
    string? Note,
    List<int>? CategoryIds,
    [Range(0, 1440)] int? PrebookAlertMinutes = null,
    List<RideStopDto>? Stops = null,
    string? MailLanguage = null) : IValidatableObject
{
    public RideRequest ToRideRequest(int companyId, int? clientId, RideSource source) =>
        new(CallId: null, source, clientId, companyId, PassengerName, PassengerPhone, Passengers,
            PickupAddress, PickupLat, PickupLng, DestinationAddress, DestinationLat, DestinationLng, PickupAt,
            TariffId: null, PaymentTypeId: null, CategoryIds, Note,
            StandId: null, ZoneId: null, PrebookAlertMinutes, Stops ?? [], MailLanguage);

    // same checks as the call center's order
    public IEnumerable<ValidationResult> Validate(ValidationContext context) =>
        ToRideRequest(0, null, RideSource.Web).Validate(context);
}

public record PartnerEstimateRequest(
    [Required, Range(-90, 90)] decimal? PickupLat,
    [Required, Range(-180, 180)] decimal? PickupLng,
    [Required, Range(-90, 90)] decimal? DestinationLat,
    [Required, Range(-180, 180)] decimal? DestinationLng,
    List<EstimateStop>? Stops = null);
