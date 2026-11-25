using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>Driver shifts from the call center's side (any staff).</summary>
public class ShiftsController(TaxiDbContext db, ShiftService shifts, DispatchNotifier notifier, ILogger<ShiftsController> log)
    : ApiControllerBase(db)
{
    /// <summary>
    /// Dispatcher's "End shift" (car popup on the map): the running shift ends with reason admin and its totals are
    /// filled; the driver's app is told at once (driver hub "shiftEnded"). 404 = unknown shift, 409 = already ended.
    /// </summary>
    [HttpPost("{id:long}/end")]
    public async Task<IActionResult> End(long id)
    {
        if (ActingUserId is not int userId) return NoActingUser();
        var shift = await Db.DriverShifts.FindAsync(id);
        if (shift is null) return NotFound();
        if (shift.EndedAt != null) return Problem(statusCode: StatusCodes.Status409Conflict, title: "The shift has already ended");

        await shifts.EndAsync(id, ShiftEndReason.Admin);
        log.LogInformation("Shift {ShiftId} of driver {DriverId} ended by user {UserId}", id, shift.DriverId, userId);
        await notifier.ShiftEnded(shift.DriverId, id);
        await notifier.UnitsChanged();
        return NoContent();
    }
}
