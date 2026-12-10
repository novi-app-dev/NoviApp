using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;
using TaxiDispatch.Api.Services.Geo;
using TaxiDispatch.Api.Services.Mail;
using TaxiDispatch.Api.Services.Reports;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Taxi orders. Flow: POST (ordered) → assign → pickup → complete; cancel / no-show end a ride early.
/// Addresses are geocoded with Nominatim, the route and price estimate come from OSRM + the tariff.
/// Rides are never deleted; finished ones move to the history database after RideArchive:AfterDays.
/// </summary>
public class RidesController(TaxiDbContext db, RideEditor editor, PhoneNormalizer phones,
    NearestUnitFinder nearest, UnitTracker tracker, DispatchNotifier notify, DocumentExpiry documents,
    CarSuggester suggester, RideOfferService offers)
    : ApiControllerBase(db)
{
    /// <param name="phone">A caller's rides, any format: rides from that number's calls or with it as passenger phone.</param>
    /// <param name="search">Text in the pickup / destination address, passenger, client, company or note; "#123" or "123" = ride id.</param>
    /// <param name="byPickup">from / to (and the order) by pickup time (order time for as-soon-as-possible rides) instead of order time.</param>
    [HttpGet]
    public async Task<PagedResult<RideDto>> GetAll(RideStatus? status, DateTime? from, DateTime? to, int? driverId,
        int? companyId, int? clientId, int? phoneNumberId, string? phone, int? paymentTypeId, string? search,
        bool byPickup = false, int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Filter(status, from, to, driverId, companyId, clientId, phoneNumberId, phone, paymentTypeId, search, byPickup);
        var total = await q.CountAsync();
        var ordered = byPickup ? q.OrderByDescending(r => r.PickupAt ?? r.CreatedAt) : q.OrderByDescending(r => r.CreatedAt);
        var items = await ordered.ThenByDescending(r => r.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(RideDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    // ---- rides list totals + export (same filters as GET; commission only for supervisors / admins) ----

    private bool SeesCommission => User.IsInRole(Roles.Supervisor) || User.IsInRole(Roles.Administrator);

    /// <summary>Sums of the completed rides in the filtered list (all pages): full price, discount, paid, VAT, net, commission.</summary>
    [HttpGet("report/totals")]
    public async Task<RideReportTotals> ReportTotals(RideStatus? status, DateTime? from, DateTime? to, int? driverId,
        int? companyId, int? clientId, int? phoneNumberId, string? phone, int? paymentTypeId, string? search,
        bool byPickup = true, CancellationToken ct = default) =>
        await RideReport.TotalsAsync(
            Filter(status, from, to, driverId, companyId, clientId, phoneNumberId, phone, paymentTypeId, search, byPickup),
            null, SeesCommission, ct);

    /// <summary>The filtered list (all pages, at most RideReport.MaxRows) as Excel or PDF (format = xlsx | pdf).</summary>
    [HttpGet("report/{format:regex(^(xlsx|pdf)$)}")]
    public async Task<IActionResult> ReportFile(string format, [FromServices] IConfiguration config, RideStatus? status,
        DateTime? from, DateTime? to, int? driverId, int? companyId, int? clientId, int? phoneNumberId, string? phone,
        int? paymentTypeId, string? search, bool byPickup = true, CancellationToken ct = default)
    {
        var q = Filter(status, from, to, driverId, companyId, clientId, phoneNumberId, phone, paymentTypeId, search, byPickup);
        return await ReportFileAsync(this, format, q, null, SeesCommission, from, to, config, ct);
    }

    /// <summary>Shared by the staff list, the archive and the partner portal.</summary>
    internal static async Task<IActionResult> ReportFileAsync(ControllerBase c, string format, IQueryable<Ride>? main,
        IQueryable<Entities.History.RideHistory>? arch, bool withCommission, DateTime? from, DateTime? to,
        IConfiguration config, CancellationToken ct, string? owner = null)
    {
        var rows = await RideReport.RowsAsync(main, arch, ct);
        if (rows is null)
            return c.Problem(statusCode: 400, title: $"Too many rides to export (more than {RideReport.MaxRows}): narrow the filters");        var totals = await RideReport.TotalsAsync(main, arch, withCommission, ct);
        var lang = Languages.FromRequest(c.HttpContext);
        var toLocal = RideReport.LocalTime(config);
        var title = Messages.T("Rides", lang) + (owner is null ? "" : $" · {owner}");
        var subtitle = RideReport.Period(from, to, toLocal);
        var stamp = toLocal(DateTime.UtcNow).ToString("yyyy-MM-dd");
        return format == "pdf"
            ? c.File(RideReport.Pdf(rows, totals, title, subtitle, withCommission, lang, toLocal), RideReport.PdfType, $"rides-{stamp}.pdf")
            : c.File(RideReport.Excel(rows, totals, title, subtitle, withCommission, lang, toLocal), RideReport.XlsxType, $"rides-{stamp}.xlsx");
    }

    private IQueryable<Ride> Filter(RideStatus? status, DateTime? from, DateTime? to, int? driverId, int? companyId,
        int? clientId, int? phoneNumberId, string? phone, int? paymentTypeId, string? search, bool byPickup)
    {
        var q = Db.Rides.AsNoTracking();
        if (status is not null) q = q.Where(r => r.Status == status);
        if (byPickup)
        {
            if (from is not null) q = q.Where(r => (r.PickupAt ?? r.CreatedAt) >= from.Value.ToUniversalTime());
            if (to is not null) q = q.Where(r => (r.PickupAt ?? r.CreatedAt) < to.Value.ToUniversalTime());
        }
        else
        {
            if (from is not null) q = q.Where(r => r.CreatedAt >= from.Value.ToUniversalTime());
            if (to is not null) q = q.Where(r => r.CreatedAt < to.Value.ToUniversalTime());
        }
        if (driverId is not null) q = q.Where(r => r.DriverId == driverId);
        if (companyId is not null) q = q.Where(r => r.CompanyId == companyId);
        if (clientId is not null) q = q.Where(r => r.ClientId == clientId);
        if (phoneNumberId is not null) q = q.Where(r => r.PhoneNumberId == phoneNumberId);
        if (paymentTypeId is not null) q = q.Where(r => r.PaymentTypeId == paymentTypeId);
        // a caller's rides: ordered from their number (call) or with it as passenger phone (typed in)
        if (!string.IsNullOrWhiteSpace(phone))
        {
            var p = phones.Normalize(phone);
            q = p is null ? q.Where(_ => false) : q.Where(r => r.PassengerPhone == p || r.PhoneNumber!.Phone == p);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            if (long.TryParse(s.TrimStart('#'), out var rideId)) q = q.Where(r => r.Id == rideId);
            else
            {
                var like = SearchText.Like(s);
                q = q.Where(r => EF.Functions.ILike(r.PickupAddress, like, "\\")
                    || EF.Functions.ILike(r.DestinationAddress ?? "", like, "\\")
                    || r.Stops.Any(st => EF.Functions.ILike(st.Address, like, "\\"))
                    || EF.Functions.ILike(r.PassengerName ?? "", like, "\\")
                    || EF.Functions.ILike(r.Note ?? "", like, "\\")
                    || (r.Client != null && EF.Functions.ILike(r.Client.Name, like, "\\"))
                    || (r.Company != null && EF.Functions.ILike(r.Company.Name, like, "\\")));
            }
        }
        return q;
    }

    /// <summary>Dispatcher board: ordered, assigned and picked-up rides, by pickup time (as-soon-as-possible rides by order time).</summary>
    [HttpGet("open")]
    public async Task<List<RideDto>> GetOpen() =>
        await WithDeclinedOfferAsync(await Db.Rides.Where(r => Ride.OpenStatuses.Contains(r.Status))
            .OrderBy(r => r.PickupAt ?? r.CreatedAt)
            .Select(RideDto.Projection).ToListAsync());

    [HttpGet("{id:long}")]
    public async Task<ActionResult<RideDto>> Get(long id) =>
        await Db.Rides.Where(r => r.Id == id).Select(RideDto.Projection).FirstOrDefaultAsync()
            is { } dto ? (await WithDeclinedOfferAsync([dto]))[0] : NotFound();

    /// <summary>Every offer of the ride to a driver and how it ended, newest first.</summary>
    [HttpGet("{id:long}/offers")]
    public async Task<List<RideOfferDto>> Offers(long id) =>
        await Db.RideOffers.Where(o => o.RideId == id).OrderByDescending(o => o.Id)
            .Select(o => new RideOfferDto(o.Id, o.DriverId, o.Driver.Name + " " + o.Driver.Surname, o.VehicleId,
                o.Vehicle == null ? null : o.Vehicle.VehicleNumber, o.OfferedAt, o.AnsweredAt, o.Answer))
            .ToListAsync();

    /// <summary>Ordered rides whose last offer the driver declined or let time out get <see cref="RideDto.DeclinedOffer"/>.</summary>
    private async Task<List<RideDto>> WithDeclinedOfferAsync(List<RideDto> rides)
    {
        var ids = rides.Where(r => r.Status == RideStatus.Ordered).Select(r => r.Id).ToList();
        if (ids.Count == 0) return rides;
        var last = (await Db.RideOffers.Where(o => ids.Contains(o.RideId))
                .Select(o => new { o.Id, o.RideId, o.DriverId, Driver = o.Driver.Name + " " + o.Driver.Surname, o.Answer, o.AnsweredAt })
                .ToListAsync())
            .GroupBy(o => o.RideId).Select(g => g.MaxBy(o => o.Id)!)
            .Where(o => o.Answer is OfferAnswer.Declined or OfferAnswer.Timeout)
            .ToDictionary(o => o.RideId, o => new DeclinedOfferDto(o.DriverId, o.Driver, o.Answer!.Value, o.AnsweredAt!.Value));
        return rides.Select(r => last.TryGetValue(r.Id, out var d) ? r with { DeclinedOffer = d } : r).ToList();
    }

    /// <summary>
    /// New order. With callId the caller's number, client/company and phone are filled in.
    /// Company defaults (tariff, payment type, discount, signature, special requests) are copied unless sent.
    /// Coordinates are optional: missing ones are looked up from the address (400 when not found).
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<RideDto>> Create(RideRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = new Ride { CreatedById = userId, CreatedAt = DateTime.UtcNow };

        // who is calling
        if (req.CallId is long callId)
        {
            var call = await Db.Calls.Where(c => c.Id == callId)
                .Select(c => new { c.PhoneNumberId, c.PhoneNumber.Phone, c.PhoneNumber.ClientId, c.PhoneNumber.CompanyId, c.AnsweredAt })
                .FirstOrDefaultAsync();
            if (call is null) return Problem(statusCode: 400, title: "Call not found");
            r.CallId = callId;
            r.CallAnsweredAt = call.AnsweredAt;
            r.PhoneNumberId = call.PhoneNumberId;
            r.ClientId = call.ClientId;
            r.CompanyId = call.CompanyId;
            if (call.Phone != PhoneNormalizer.Anonymous) r.PassengerPhone = call.Phone;
        }
        if (await editor.ApplyAsync(r, req, isNew: true, userId) is { } error) return Problem(statusCode: 400, title: error);

        Db.Rides.Add(r);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return CreatedAtAction(nameof(Get), new { id = r.Id }, (await Get(r.Id)).Value);
    }

    /// <summary>Changes an open ride (ordered, assigned or picked up, e.g. a new destination on the way); re-geocodes, re-routes and re-estimates as needed.</summary>
    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, RideRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.Include(x => x.Categories).Include(x => x.Stops).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (!Ride.OpenStatuses.Contains(r.Status)) return WrongState(r, "changed");
        if (await editor.ApplyAsync(r, req, isNew: false, userId) is { } error) return Problem(statusCode: 400, title: error);
        r.UpdatedById = userId;
        r.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    // ---- status flow ----

    /// <summary>
    /// Offers the ride to a driver (and vehicle, default = the driver's default vehicle): status assigning until the driver
    /// accepts in the app (ride_offers, pushed to the driver hub) or the dispatcher confirms (POST {id}/confirm).
    /// Also from assigning / assigned = another car (the old offer is withdrawn).
    /// driverId null while assigning / assigned = unassign.
    /// Special requests the driver/vehicle don't meet are returned as a warning; the assignment still happens.
    /// So are expired driver / vehicle documents.
    /// </summary>
    [HttpPost("{id:long}/assign")]
    public async Task<ActionResult<AssignResult>> Assign(long id, AssignRequest req)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Ordered or RideStatus.Assigning or RideStatus.Assigned)) return WrongState(r, "assigned");

        if (req.DriverId is null)
        {
            if (!Ride.CarStatuses.Contains(r.Status)) return WrongState(r, "unassigned");
            RideOfferService.BackToOrdered(r);
            var withdrawn = await offers.CloseAsync(r.Id, OfferAnswer.Withdrawn);
            await Db.SaveChangesAsync();
            await notify.RideChanged(r.Id);
            await offers.NotifyAsync(withdrawn);
            return new AssignResult([], []);
        }

        var driver = await Db.Drivers.Where(d => d.Id == req.DriverId)
            .Select(d => new { d.Active, d.Blocked, d.DefaultVehicleId }).FirstOrDefaultAsync();
        if (driver is null || !driver.Active || driver.Blocked)
            return Problem(statusCode: 400, title: "Driver does not exist, is inactive or blocked");

        var vehicleId = req.VehicleId ?? driver.DefaultVehicleId;
        if (vehicleId is not null && !await Db.Vehicles.AnyAsync(v => v.Id == vehicleId && v.Active && !v.Blocked))
            return Problem(statusCode: 400, title: "Vehicle does not exist, is inactive or blocked");

        r.Status = RideStatus.Assigning;
        r.DriverId = req.DriverId;
        r.VehicleId = vehicleId;
        r.AssignedAt = DateTime.UtcNow;
        r.AssignDistanceM = await AssignDistanceAsync(r, vehicleId);
        // the old offer (another car, or the same one again) ends first: one waiting offer per ride
        await using (var tx = await Db.Database.BeginTransactionAsync())
        {
            var closed = await offers.CloseAsync(r.Id, OfferAnswer.Withdrawn);
            await Db.SaveChangesAsync();
            var opened = offers.Open(r);
            await Db.SaveChangesAsync();
            await tx.CommitAsync();
            await notify.RideChanged(r.Id);
            await offers.NotifyAsync(closed, opened);
        }

        var missing = await MissingSpecialRequestsAsync(id, [(req.DriverId, vehicleId)]);
        // expired documents of this driver / car: a warning like the special requests, the assignment still happens
        var expired = (await documents.FindAsync(-1, req.DriverId, vehicleId ?? 0)).ToList();
        return new AssignResult(missing[(req.DriverId, vehicleId)], expired);
    }

    /// <summary>
    /// Free cars nearest to the pickup of an ordered / assigned ride, by driving time (OSRM; straight line when routing is down).
    /// Only cars with an active, unblocked vehicle and no assigned / picked-up ride. Driver = the vehicle's active, unblocked
    /// default driver; null when it has none (the car is shown but can't be assigned with one click).
    /// </summary>
    [HttpGet("{id:long}/nearest-units")]
    public async Task<ActionResult<List<NearestUnitDto>>> NearestUnits(long id, int limit = 5, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 20);
        var r = await Db.Rides.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Ordered or RideStatus.Assigning or RideStatus.Assigned)) return WrongState(r, "assigned");
        if (r is not { PickupLat: { } plat, PickupLng: { } plng })
            return Problem(statusCode: 400, title: "The ride has no pickup coordinates");
        // all free cars, those missing a special request carry a warning (the dispatcher decides)
        var categoryIds = await Db.RideCategories.Where(rc => rc.RideId == id).Select(rc => rc.CategoryId).ToListAsync(ct);
        return await nearest.FindAsync(new GeoPoint((double)plat, (double)plng), categoryIds, onlyMatching: false, limit, ct);
    }

    /// <summary>The car to send for a waiting ride, by its stand, zone and special requests (see <see cref="CarSuggester"/>).</summary>
    [HttpGet("{id:long}/suggestion")]
    public async Task<ActionResult<CarSuggestion>> Suggestion(long id, CancellationToken ct = default)
    {
        var r = await Db.Rides.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return NotFound();
        if (r.Status is not RideStatus.Ordered) return WrongState(r, "assigned");
        if (r is not { PickupLat: { } plat, PickupLng: { } plng })
            return Problem(statusCode: 400, title: "The ride has no pickup coordinates");
        var categoryIds = await Db.RideCategories.Where(rc => rc.RideId == id).Select(rc => rc.CategoryId).ToListAsync(ct);
        return await suggester.SuggestAsync(new GeoPoint((double)plat, (double)plng), r.StandId, r.ZoneId, categoryIds, ct);
    }

    /// <summary>
    /// Route and price estimate for the order form, before the ride is saved. Tariff and discount are chosen the same way
    /// as when the ride is created: tariffId, else the company's default tariff, else the default tariff.
    /// Without routing, km / minutes / price are null.
    /// </summary>
    [HttpPost("estimate")]
    public async Task<ActionResult<EstimateResult>> Estimate(EstimateRequest req, CancellationToken ct)
    {
        var (result, error) = await editor.EstimateAsync(req, ct);
        return result is null ? Problem(statusCode: 400, title: error) : result;
    }

    [HttpPost("{id:long}/pickup")]
    public async Task<IActionResult> Pickup(long id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (!Ride.CarStatuses.Contains(r.Status)) return WrongState(r, "picked up"); // unconfirmed: the pickup confirms it
        r.Status = RideStatus.PickedUp;
        r.PickedUpAt = DateTime.UtcNow;
        var closed = await offers.CloseAsync(r.Id, OfferAnswer.Accepted);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        await offers.NotifyAsync(closed);
        return NoContent();
    }

    /// <summary>Ends the ride. Final km default to the route km; final price is computed from the tariff unless sent.</summary>
    [HttpPost("{id:long}/complete")]
    public async Task<ActionResult<RideDto>> Complete(long id, CompleteRideRequest req)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var r = await Db.Rides.Include(x => x.Tariff).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (r.Status != RideStatus.PickedUp) return WrongState(r, "completed");
        r.Status = RideStatus.Completed;
        r.CompletedAt = DateTime.UtcNow;
        r.FinalDistanceKm = req.FinalDistanceKm ?? r.RouteDistanceKm;
        r.WaitMinutes = req.WaitMinutes;
        decimal? computedFull = null;
        if (req.FinalPrice is null && r.FinalDistanceKm is { } km)
        {
            r.FinalPrice = PriceCalculator.Final(r.Tariff, km, req.WaitMinutes ?? 0, r.DiscountPercent);
            computedFull = PriceCalculator.FullFinal(r.Tariff, km, req.WaitMinutes ?? 0);
        }
        else r.FinalPrice = req.FinalPrice;
        // payment terms frozen now: monthly payment = 0 %, else the driver's own % else the global default; VAT + amounts
        await RidePayment.ApplyAsync(Db, r, computedFull, freeze: true);
        // the company gets the ride email (sent in the background, saved together with the completion)
        await RideEmailService.QueueAsync(Db, r);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return (await Get(id)).Value!;
    }

    /// <summary>The ride's emails to the company and the app user (live or archived ride), newest first.</summary>
    [HttpGet("{id:long}/emails")]
    public async Task<List<RideEmailDto>> GetEmails(long id, [FromServices] RideEmailService mail, CancellationToken ct) =>
        await mail.ListAsync(id, ct);

    /// <summary>Sends the ride email now (again) to the current address of the company (to=company, default) or the app user (to=appUser). Completed rides only.</summary>
    [HttpPost("{id:long}/email")]
    public async Task<ActionResult<RideEmailDto>> SendEmail(long id, [FromServices] RideEmailService mail, CancellationToken ct,
        [FromQuery] RideEmailRecipient to = RideEmailRecipient.Company)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var result = await mail.SendNowAsync(id, userId, to, ct);
        return result.Email is { } sent ? sent : Problem(statusCode: result.Status, title: result.Error);
    }

    /// <summary>Cancels an ordered, assigning or assigned ride. Not once the passenger is in the car (picked up): complete it instead.</summary>
    [HttpPost("{id:long}/cancel")]
    public async Task<IActionResult> Cancel(long id, CancelRideRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Ordered or RideStatus.Assigning or RideStatus.Assigned)) return WrongState(r, "cancelled");
        r.Status = RideStatus.Cancelled;
        r.CancelledAt = DateTime.UtcNow;
        r.CancelledById = userId;
        r.CancelReason = req.Reason;
        var closed = await offers.CloseAsync(r.Id, OfferAnswer.Withdrawn);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        await offers.NotifyAsync(closed);
        return NoContent();
    }

    /// <summary>The driver arrived but the passenger didn't show up.</summary>
    [HttpPost("{id:long}/no-show")]
    public async Task<IActionResult> NoShow(long id)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (!Ride.CarStatuses.Contains(r.Status)) return WrongState(r, "marked as no-show");
        r.Status = RideStatus.NoShow;
        r.CancelledAt = DateTime.UtcNow;
        r.CancelledById = userId;
        r.CancelReason = "No show";
        var closed = await offers.CloseAsync(r.Id, OfferAnswer.Accepted); // the car went there
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        await offers.NotifyAsync(closed);
        return NoContent();
    }

    /// <summary>
    /// The offered driver accepted by radio / phone (drivers with the app accept there): assigning → assigned
    /// ("Drive to target"); the waiting offer counts as accepted.
    /// </summary>
    [HttpPost("{id:long}/confirm")]
    public async Task<IActionResult> Confirm(long id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status != RideStatus.Assigning) return WrongState(r, "confirmed");
        r.Status = RideStatus.Assigned;
        var closed = await offers.CloseAsync(r.Id, OfferAnswer.Accepted);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        await offers.NotifyAsync(closed);
        return NoContent();
    }

    /// <summary>
    /// Removes a finished ride (completed, cancelled, no-show): status deleted, the row stays (who / when in rides_audit).
    /// Deleted rides drop out of the dashboard, statements and caller counts; ride search still finds them.
    /// </summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:long}/delete")]
    public async Task<IActionResult> Delete(long id)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status is not (RideStatus.Completed or RideStatus.Cancelled or RideStatus.NoShow)) return WrongState(r, "deleted");
        r.Status = RideStatus.Deleted;
        r.UpdatedById = userId;
        r.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    /// <summary>Corrects the final price / km / waiting of a completed ride.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:long}/final")]
    public async Task<IActionResult> CorrectFinal(long id, CorrectFinalRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.FindAsync(id);
        if (r is null) return NotFound();
        if (r.Status != RideStatus.Completed) return WrongState(r, "corrected");
        r.FinalPrice = req.FinalPrice;
        r.FinalDistanceKm = req.FinalDistanceKm;
        r.WaitMinutes = req.WaitMinutes;
        await RidePayment.ApplyAsync(Db, r, null, freeze: false); // frozen % and VAT rate kept, amounts recomputed
        r.UpdatedById = userId;
        r.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    // ---- special requests ----

    [HttpGet("{id:long}/categories")]
    public async Task<ActionResult<List<CategoryDto>>> GetCategories(long id)
    {
        if (!await Db.Rides.AnyAsync(r => r.Id == id)) return NotFound();
        return await Db.RideCategories.Where(rc => rc.RideId == id).Select(rc => rc.Category)
            .OrderBy(c => c.TypeId).ThenBy(c => c.Name).Select(CategoryDto.Projection).ToListAsync();
    }

    [HttpPut("{id:long}/categories")]
    public async Task<IActionResult> SetCategories(long id, List<int> categoryIds)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await Db.Rides.Include(x => x.Categories).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (!Ride.OpenStatuses.Contains(r.Status)) return WrongState(r, "changed");
        if (await editor.SetCategoriesAsync(r, categoryIds, userId) is { } error) return Problem(statusCode: 400, title: error);
        await Db.SaveChangesAsync();
        await notify.RideChanged(r.Id);
        return NoContent();
    }

    // ---- helpers ----

    /// <summary>
    /// Straight-line metres from the assigned car's live position (feed title = vehicle_number) to the pickup, for the
    /// pickup radius statistics. Null when the car or the pickup has no position.
    /// </summary>
    private async Task<int?> AssignDistanceAsync(Ride r, int? vehicleId)
    {
        if (vehicleId is null || r is not { PickupLat: { } plat, PickupLng: { } plng }) return null;
        var number = await Db.Vehicles.Where(v => v.Id == vehicleId).Select(v => v.VehicleNumber).FirstOrDefaultAsync();
        var unit = number is null ? null : tracker.Current.Units.FirstOrDefault(u => u.Title == number);
        return unit is null ? null
            : (int)Math.Round(new GeoPoint(unit.Lat, unit.Lng).DistanceKm(new GeoPoint((double)plat, (double)plng)) * 1000);
    }

    /// <summary>
    /// Special requests of the ride that a driver / vehicle pair doesn't meet: driver categories the driver lacks,
    /// vehicle categories the vehicle lacks. One entry per distinct pair.
    /// </summary>
    private async Task<Dictionary<(int? DriverId, int? VehicleId), List<CategoryDto>>> MissingSpecialRequestsAsync(
        long rideId, IReadOnlyCollection<(int? DriverId, int? VehicleId)> pairs, CancellationToken ct = default)
    {
        var categoryIds = await Db.RideCategories.Where(rc => rc.RideId == rideId).Select(rc => rc.CategoryId).ToListAsync(ct);
        return await nearest.MissingAsync(categoryIds, pairs, ct);
    }

    private ObjectResult WrongState(Ride r, string action) =>
        Problem(statusCode: StatusCodes.Status409Conflict,
            title: $"A ride with status {SnakeCaseEnumConverter<RideStatus>.ToDb(r.Status)} can't be {action}");
}

public record RideDto(
    long Id, RideStatus Status, RideSource Source,
    long? CallId, DateTime? CallAnsweredAt, int? PhoneNumberId, int? ClientId, string? Client, int? CompanyId, string? Company,
    string? PassengerName, string? PassengerPhone, short Passengers,
    string PickupAddress, decimal? PickupLat, decimal? PickupLng,
    string? DestinationAddress, decimal? DestinationLat, decimal? DestinationLng, DateTime? PickupAt,
    int? PrebookAlertMinutes,
    decimal? RouteDistanceKm, int? RouteDurationMin,
    int TariffId, string Tariff, int? PaymentTypeId, string? PaymentType, decimal? DiscountPercent, bool SignatureRequired,
    decimal? EstimatedPriceMin, decimal? EstimatedPriceMax, decimal? FinalPrice, decimal? FinalDistanceKm, int? WaitMinutes,
    decimal? CommissionPercent, int? AssignDistanceM,
    int? ZoneId, string? Zone, int? StandId, string? Stand,
    int? DriverId, string? Driver, string? DriverNumber, int? VehicleId, string? Vehicle,
    DateTime? AssignedAt, DateTime? PickedUpAt, DateTime? CompletedAt,
    DateTime? CancelledAt, int? CancelledById, string? CancelReason, string? Note,
    List<CategoryDto> SpecialRequests,
    int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt,
    List<RideStopDto> Stops)
{
    public static readonly System.Linq.Expressions.Expression<Func<Ride, RideDto>> Projection =
        r => new RideDto(r.Id, r.Status, r.Source,
            r.CallId, r.CallAnsweredAt, r.PhoneNumberId, r.ClientId, r.Client!.Name, r.CompanyId, r.Company!.Name,
            r.PassengerName, r.PassengerPhone, r.Passengers,
            r.PickupAddress, r.PickupLat, r.PickupLng,
            r.DestinationAddress, r.DestinationLat, r.DestinationLng, r.PickupAt,
            r.PrebookAlertMinutes,
            r.RouteDistanceKm, r.RouteDurationMin,
            r.TariffId, r.Tariff.Name, r.PaymentTypeId, r.PaymentType!.Name, r.DiscountPercent, r.SignatureRequired,
            r.EstimatedPriceMin, r.EstimatedPriceMax, r.FinalPrice, r.FinalDistanceKm, r.WaitMinutes,
            r.CommissionPercent, r.AssignDistanceM,
            r.ZoneId, r.Zone!.Title, r.StandId, r.Stand!.Title,
            r.DriverId, r.Driver == null ? null : r.Driver.Name + " " + r.Driver.Surname, r.Driver!.DriverNumber,
            r.VehicleId, r.Vehicle!.Registration,
            r.AssignedAt, r.PickedUpAt, r.CompletedAt,
            r.CancelledAt, r.CancelledById, r.CancelReason, r.Note,
            r.Categories.Select(rc => new CategoryDto(rc.Category.Id, rc.Category.TypeId, rc.Category.Type.Type,
                rc.Category.Name, rc.Category.Description)).ToList(),
            r.CreatedById, r.CreatedAt, r.UpdatedById, r.UpdatedAt,
            r.Stops.OrderBy(s => s.Position).Select(s => new RideStopDto(s.Address, s.Lat, s.Lng)).ToList())
        {
            FullPrice = r.FullPrice, DiscountAmount = r.DiscountAmount, VatPercent = r.VatPercent, VatAmount = r.VatAmount,
            NetPrice = r.NetPrice, CommissionAmount = r.CommissionAmount, DriverMonthlyPayment = r.DriverMonthlyPayment,
            MailLanguage = r.MailLanguage, MobileUserId = r.MobileUserId,
            MobileUser = r.MobileUser == null ? null : r.MobileUser.Name + " " + r.MobileUser.Surname,
        };

    /// <summary>Payment breakdown saved on completion (Services/RidePayment.cs); null unless completed with a price.</summary>
    public decimal? FullPrice { get; init; }
    public decimal? DiscountAmount { get; init; }
    public decimal? VatPercent { get; init; }
    public decimal? VatAmount { get; init; }
    public decimal? NetPrice { get; init; }
    public decimal? CommissionAmount { get; init; }
    public bool? DriverMonthlyPayment { get; init; }

    /// <summary>Language of the ride-end email to the company (en, sl, de, sr; null = Slovenian).</summary>
    public string? MailLanguage { get; init; }

    /// <summary>The app customer of the ride (gets the ride-end email when they have an email address).</summary>
    public int? MobileUserId { get; init; }
    public string? MobileUser { get; init; }

    /// <summary>Ordered ride whose last offer the driver declined or let time out (board / ride details); else null.</summary>
    public DeclinedOfferDto? DeclinedOffer { get; init; }
}

public record DeclinedOfferDto(int DriverId, string? Driver, OfferAnswer Answer, DateTime AnsweredAt);

/// <param name="Answer">Null = still waiting for the driver.</param>
public record RideOfferDto(long Id, int DriverId, string Driver, int? VehicleId, string? Vehicle, DateTime OfferedAt,
    DateTime? AnsweredAt, OfferAnswer? Answer);

/// <summary>An extra stop on the way (also the request shape: lat/lng optional, looked up from the address when missing).</summary>
public record RideStopDto(
    [Required, MaxLength(300)] string Address,
    [Range(-90, 90)] decimal? Lat,
    [Range(-180, 180)] decimal? Lng);

/// <summary>A stop for the route estimate (coordinates required).</summary>
public record EstimateStop([Range(-90, 90)] decimal Lat, [Range(-180, 180)] decimal Lng);

/// <param name="CategoryIds">Special requests. Null = take the company's (new ride or other company).</param>
/// <param name="StandId">Stand picked in the order form. Null = the stand whose address area holds the pickup
/// (re-checked when the pickup changes), 0 = no stand.</param>
/// <param name="PrebookAlertMinutes">Pre-booking: minutes before pickup when it turns red in the Pre-booked list; null = the default setting.</param>
/// <param name="ZoneId">Zone picked in the order form; null = the zone polygon holding the pickup, 0 = no zone.</param>
public record RideRequest(
    long? CallId,
    RideSource Source,
    int? ClientId,
    int? CompanyId,
    [MaxLength(200)] string? PassengerName,
    [MaxLength(30)] string? PassengerPhone,
    [Range(1, 20)] short? Passengers,
    [Required, MaxLength(300)] string PickupAddress,
    [Range(-90, 90)] decimal? PickupLat,
    [Range(-180, 180)] decimal? PickupLng,
    [MaxLength(300)] string? DestinationAddress,
    [Range(-90, 90)] decimal? DestinationLat,
    [Range(-180, 180)] decimal? DestinationLng,
    DateTime? PickupAt,
    int? TariffId,
    int? PaymentTypeId,
    List<int>? CategoryIds,
    string? Note,
    int? StandId = null,
    int? ZoneId = null,
    [Range(0, 1440)] int? PrebookAlertMinutes = null,
    List<RideStopDto>? Stops = null,
    string? MailLanguage = null,
    int? MobileUserId = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext _)
    {
        if (MailLanguage is not null && !Languages.IsSupported(MailLanguage))
            yield return new("Language must be en, sl, de or sr", [nameof(MailLanguage)]);
        if (Stops is { Count: > RideStop.Max })
            yield return new("At most 3 stops", [nameof(Stops)]); // = RideStop.Max (catalog text)
        if (Stops?.Any(s => string.IsNullOrWhiteSpace(s.Address)) == true)
            yield return new("Every stop needs an address", [nameof(Stops)]);
        if (Stops?.Any(s => (s.Lat is null) != (s.Lng is null)) == true)
            yield return new("Send both Lat and Lng of a stop or neither", [nameof(Stops)]);
        if (Stops is { Count: > 0 } && string.IsNullOrWhiteSpace(DestinationAddress))
            yield return new("Enter the destination after the stops", [nameof(DestinationAddress)]);
        if ((PickupLat is null) != (PickupLng is null))
            yield return new("Send both PickupLat and PickupLng or neither", [nameof(PickupLat)]);
        if ((DestinationLat is null) != (DestinationLng is null))
            yield return new("Send both DestinationLat and DestinationLng or neither", [nameof(DestinationLat)]);
        if (DestinationLat is not null && string.IsNullOrWhiteSpace(DestinationAddress))
            yield return new("DestinationAddress is required with destination coordinates", [nameof(DestinationAddress)]);
    }
}

public record AssignRequest(int? DriverId, int? VehicleId);

/// <param name="MissingSpecialRequests">Ride categories the assigned driver / vehicle don't have (a warning).</param>
/// <param name="ExpiredDocuments">Expired current documents of the assigned driver and vehicle (warning only).</param>
public record AssignResult(List<CategoryDto> MissingSpecialRequests, List<ExpiringDocumentDto> ExpiredDocuments);

/// <param name="DistanceKm">Driving km to the pickup (straight line when ByRoad = false).</param>
/// <param name="EtaMin">Driving minutes to the pickup; null when routing is down or found no route.</param>
public record NearestUnitDto(int FeedId, string Title, double Lat, double Lng, short Heading,
    UnitVehicle Vehicle, UnitDriver? Driver, decimal DistanceKm, int? EtaMin, bool ByRoad,
    List<CategoryDto> MissingSpecialRequests);

/// <param name="CompanyId">Company ordering; else the client's company. Gives the default tariff and discount.</param>
public record EstimateRequest(
    [Required, Range(-90, 90)] decimal? PickupLat,
    [Required, Range(-180, 180)] decimal? PickupLng,
    [Required, Range(-90, 90)] decimal? DestinationLat,
    [Required, Range(-180, 180)] decimal? DestinationLng,
    int? TariffId,
    int? CompanyId,
    int? ClientId,
    List<EstimateStop>? Stops = null);

/// <param name="Shape">Route line as [lat, lng] points for the map.</param>
public record EstimateResult(int TariffId, string Tariff, decimal? DiscountPercent,
    decimal? DistanceKm, int? DurationMin, decimal? PriceMin, decimal? PriceMax, List<double[]>? Shape);

public record CompleteRideRequest(
    [Range(0, 10000)] decimal? FinalDistanceKm,
    [Range(0, 10000)] int? WaitMinutes,
    [Range(0, 100000)] decimal? FinalPrice);

public record CancelRideRequest([MaxLength(300)] string? Reason);

public record CorrectFinalRequest(
    [Range(0, 10000)] decimal? FinalDistanceKm,
    [Range(0, 10000)] int? WaitMinutes,
    [Range(0, 100000)] decimal FinalPrice);
