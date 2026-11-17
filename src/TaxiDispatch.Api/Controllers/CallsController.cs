using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Call flow: POST incoming (from the phone system) → POST {id}/answer (dispatcher) → POST {id}/end.
/// Only the last month of calls is kept.
/// </summary>
public class CallsController(TaxiDbContext db, PhoneNormalizer phones, CallerInfoService callers, DispatchNotifier notify)
    : ApiControllerBase(db)
{
    [HttpGet]
    public async Task<PagedResult<CallDto>> GetAll(DateTime? from, DateTime? to, int? phoneNumberId,
        bool? answered, int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Db.Calls.AsQueryable();
        if (from is not null) q = q.Where(c => c.CallAt >= from.Value.ToUniversalTime());
        if (to is not null) q = q.Where(c => c.CallAt < to.Value.ToUniversalTime());
        if (phoneNumberId is not null) q = q.Where(c => c.PhoneNumberId == phoneNumberId);
        if (answered is not null) q = q.Where(c => (c.AnsweredAt != null) == answered);
        var total = await q.CountAsync();
        var items = await q.OrderByDescending(c => c.CallAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(CallDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<CallDto>> Get(long id) =>
        await Db.Calls.Where(c => c.Id == id).Select(CallDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    /// <summary>
    /// A call comes in. Adds the number if it is new, increments its call counter,
    /// logs the call and returns who is calling, all in one round trip for the dispatcher screen.
    /// </summary>
    [Authorize(Policy = Policies.PhoneSystem)]
    [HttpPost("incoming")]
    public async Task<ActionResult<IncomingCallResponse>> Incoming(IncomingCallRequest req)
    {
        var phone = phones.Normalize(req.Phone) ?? PhoneNormalizer.Anonymous;
        var now = DateTime.UtcNow;

        await using var tx = await Db.Database.BeginTransactionAsync();
        // atomic insert-or-increment on the unique phone index
        var phoneNumberId = (await Db.Database.SqlQuery<int>($"""
            INSERT INTO phone_numbers (phone, call_count, success_count, first_call_at, last_call_at, created_at)
            VALUES ({phone}, 1, 0, {now}, {now}, {now})
            ON CONFLICT (phone) DO UPDATE
               SET call_count    = phone_numbers.call_count + 1,
                   first_call_at = COALESCE(phone_numbers.first_call_at, EXCLUDED.first_call_at),
                   last_call_at  = EXCLUDED.last_call_at
            RETURNING id AS "Value"
            """).ToListAsync()).Single();

        var call = new Call { PhoneNumberId = phoneNumberId, CallAt = now };
        Db.Calls.Add(call);
        await Db.SaveChangesAsync();
        await tx.CommitAsync();

        var caller = (await callers.GetAsync(phoneNumberId))!;
        var response = new IncomingCallResponse(call.Id, caller);
        await notify.IncomingCall(await UsersWithExtensionsAsync(req.Extensions), response);
        return CreatedAtAction(nameof(Get), new { id = call.Id }, response);
    }

    /// <summary>
    /// More extensions started ringing for a call already reported (e.g. a ring group). Their dispatchers get the
    /// incoming-call pop-up too; nothing is stored.
    /// </summary>
    [Authorize(Policy = Policies.PhoneSystemOnly)]
    [HttpPost("{id:long}/ringing")]
    public async Task<IActionResult> Ringing(long id, RingingRequest req)
    {
        var call = await Db.Calls.Where(c => c.Id == id)
            .Select(c => new { c.PhoneNumberId, c.AnsweredAt, c.EndedAt }).FirstOrDefaultAsync();
        if (call is null) return NotFound();
        var userIds = await UsersWithExtensionsAsync(req.Extensions);
        if (call.AnsweredAt is null && call.EndedAt is null && userIds.Count > 0)
            await notify.IncomingCall(userIds, new IncomingCallResponse(id, (await callers.GetAsync(call.PhoneNumberId))!));
        return NoContent();
    }

    /// <summary>The logged-in dispatcher picks up. A second answer of the same call is ignored.</summary>
    [HttpPost("{id:long}/answer")]
    public async Task<IActionResult> Answer(long id)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Calls.AnyAsync(c => c.Id == id)) return NotFound();
        var taken = await Db.Calls.Where(c => c.Id == id && c.AnsweredAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.AnsweredAt, DateTime.UtcNow)
                .SetProperty(c => c.AnsweredById, userId));
        if (taken == 1) await notify.CallTaken(id, userId);
        return NoContent();
    }

    /// <summary>
    /// The phone system says which extension picked up. The dispatcher with that extension is stored as the one who
    /// answered and their call center opens the order form for the caller. An unknown extension (not a dispatcher)
    /// is ignored. Only the first answer counts.
    /// </summary>
    [Authorize(Policy = Policies.PhoneSystemOnly)]
    [HttpPost("{id:long}/answered")]
    public async Task<IActionResult> Answered(long id, AnsweredRequest req)
    {
        var call = await Db.Calls.Where(c => c.Id == id).Select(c => new { c.PhoneNumberId }).FirstOrDefaultAsync();
        if (call is null) return NotFound();
        var ext = UsersController.CleanExtension(req.Extension);
        var userId = ext is null ? null
            : await Db.Users.Where(u => u.Extension == ext && u.DisabledAt == null).Select(u => (int?)u.Id).FirstOrDefaultAsync();
        if (userId is null) return NoContent();

        var taken = await Db.Calls.Where(c => c.Id == id && c.AnsweredAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.AnsweredAt, DateTime.UtcNow)
                .SetProperty(c => c.AnsweredById, userId));
        if (taken == 1)
        {
            await notify.CallTaken(id, userId.Value);
            await notify.CallAnswered(userId.Value, new IncomingCallResponse(id, (await callers.GetAsync(call.PhoneNumberId))!));
        }
        return NoContent();
    }

    /// <summary>Active users with one of these extensions; empty when none sent or none matches (= everyone is told).</summary>
    private async Task<List<int>> UsersWithExtensionsAsync(IEnumerable<string>? extensions)
    {
        var list = (extensions ?? []).Select(UsersController.CleanExtension).OfType<string>().Distinct().ToList();
        if (list.Count == 0) return [];
        return await Db.Users.Where(u => u.Extension != null && list.Contains(u.Extension) && u.DisabledAt == null)
            .Select(u => u.Id).ToListAsync();
    }

    /// <summary>
    /// The call ends. When successful, the number's success counter goes up by one.
    /// Ending the same call twice is ignored, so it is never counted twice.
    /// </summary>
    [Authorize(Policy = Policies.PhoneSystem)]
    [HttpPost("{id:long}/end")]
    public async Task<IActionResult> End(long id, EndCallRequest req)
    {
        var phoneNumberId = await Db.Calls.Where(c => c.Id == id).Select(c => (int?)c.PhoneNumberId).FirstOrDefaultAsync();
        if (phoneNumberId is null) return NotFound();

        await using var tx = await Db.Database.BeginTransactionAsync();
        var ended = await Db.Calls.Where(c => c.Id == id && c.EndedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.EndedAt, DateTime.UtcNow)
                .SetProperty(c => c.IsSuccessful, req.IsSuccessful));
        // counter only, so updated_by / updated_at (manual edits) stay untouched
        if (ended == 1 && req.IsSuccessful)
            await Db.PhoneNumbers.Where(p => p.Id == phoneNumberId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.SuccessCount, p => p.SuccessCount + 1));
        await tx.CommitAsync();
        if (ended == 1) await notify.CallEnded(id);
        return NoContent();
    }

    /// <summary>Removes the call from the log. The number's counters are not changed.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        return await Db.Calls.Where(c => c.Id == id).ExecuteDeleteAsync() == 0 ? NotFound() : NoContent();
    }
}

public record CallDto(long Id, int PhoneNumberId, string Phone, DateTime CallAt, DateTime? AnsweredAt,
    DateTime? EndedAt, int? AnsweredById, bool IsSuccessful)
{
    public static readonly System.Linq.Expressions.Expression<Func<Call, CallDto>> Projection =
        c => new CallDto(c.Id, c.PhoneNumberId, c.PhoneNumber.Phone, c.CallAt, c.AnsweredAt,
            c.EndedAt, c.AnsweredById, c.IsSuccessful);
}

/// <summary>
/// Phone = caller ID in any format; empty for a hidden number. Extensions = the extensions ringing (optional): only
/// their dispatchers get the pop-up; none sent or none known = every dispatcher.
/// </summary>
public record IncomingCallRequest(string? Phone, List<string>? Extensions = null);

public record RingingRequest(List<string> Extensions);

public record AnsweredRequest(string? Extension);

public record IncomingCallResponse(long CallId, CallerInfo Caller);

public record EndCallRequest(bool IsSuccessful);
