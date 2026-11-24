using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Customers of the mobile app, for the admin screen (the app's own sign-up / login API comes later). Read: any staff;
/// change: Supervisor. Deactivated, never deleted. Saving links the phone to its phone_numbers row (created when missing),
/// so callers and app users are one customer. Favourite addresses: /api/mobile-users/{id}/addresses.
/// </summary>
[Route("api/mobile-users")]
public class MobileUsersController(TaxiDbContext db, PhoneNormalizer phones, IPasswordHasher<MobileUser> hasher)
    : ApiControllerBase(db)
{
    /// <param name="search">part of name, surname, phone or e-mail</param>
    [HttpGet]
    public async Task<PagedResult<MobileUserDto>> GetAll(string? search, int? clientId, bool includeInactive = false,
        int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Db.MobileUsers.AsQueryable();
        if (!includeInactive) q = q.Where(m => m.Active);
        if (clientId is not null) q = q.Where(m => m.ClientId == clientId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = SearchText.Like(search.Trim());
            var digits = new string(search.Where(char.IsDigit).ToArray()).TrimStart('0');
            q = q.Where(m => EF.Functions.ILike(m.Name, like, "\\") || EF.Functions.ILike(m.Surname, like, "\\")
                          || EF.Functions.ILike(m.Email ?? "", like, "\\")
                          || (digits.Length >= 3 && m.Phone.Contains(digits)));
        }
        var total = await q.CountAsync();
        var items = await q.OrderBy(m => m.Surname).ThenBy(m => m.Name).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(MobileUserDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<MobileUserDto>> Get(int id) =>
        await Db.MobileUsers.Where(m => m.Id == id).Select(MobileUserDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<MobileUserDto>> Create(MobileUserRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var m = new MobileUser { CreatedAt = DateTime.UtcNow };
        if (await ApplyAsync(m, req, userId) is { } error) return error;
        Db.MobileUsers.Add(m);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = m.Id }, (await Get(m.Id)).Value);
    }

    /// <summary>Password is changed only when a new one is sent.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, MobileUserRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var m = await Db.MobileUsers.FindAsync(id);
        if (m is null) return NotFound();
        if (await ApplyAsync(m, req, userId) is { } error) return error;
        m.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:int}/deactivate")]
    public Task<IActionResult> Deactivate(int id) => SetActiveAsync(id, false);

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:int}/activate")]
    public Task<IActionResult> Activate(int id) => SetActiveAsync(id, true);

    private async Task<IActionResult> SetActiveAsync(int id, bool active)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var m = await Db.MobileUsers.FindAsync(id);
        if (m is null) return NotFound();
        if (m.Active != active)
        {
            m.Active = active;
            m.UpdatedAt = DateTime.UtcNow;
            await Db.SaveChangesAsync();
        }
        return NoContent();
    }

    private async Task<ObjectResult?> ApplyAsync(MobileUser m, MobileUserRequest req, int userId)
    {
        var phone = phones.Normalize(req.Phone);
        if (phone is null || phone == PhoneNormalizer.Anonymous) return Problem(statusCode: 400, title: "Phone is not a valid number");
        if (req.ClientId is not null && !await Db.Clients.AnyAsync(c => c.Id == req.ClientId))
            return Problem(statusCode: 400, title: "Client not found");
        if (m.Phone != phone)
        {
            m.Phone = phone;
            // the same customer as the caller with this number (row created like an unknown caller's, with who added it)
            var number = await Db.PhoneNumbers.FirstOrDefaultAsync(p => p.Phone == phone);
            if (number is null)
            {
                number = new PhoneNumber { Phone = phone, CreatedById = userId, CreatedAt = DateTime.UtcNow };
                Db.PhoneNumbers.Add(number);
            }
            m.PhoneNumber = number;
        }
        m.Name = req.Name.Trim();
        m.Surname = req.Surname.Trim();
        m.Email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim().ToLowerInvariant();
        m.ClientId = req.ClientId;
        m.Blocked = req.Blocked;
        if (!string.IsNullOrEmpty(req.Password)) m.PasswordHash = hasher.HashPassword(m, req.Password);
        return null;
    }

    // ---- favourite addresses ----

    [HttpGet("{id:int}/addresses")]
    public async Task<ActionResult<List<MobileUserAddressDto>>> GetAddresses(int id)
    {
        if (!await Db.MobileUsers.AnyAsync(m => m.Id == id)) return NotFound();
        return await Db.MobileUserAddresses.Where(a => a.MobileUserId == id).OrderBy(a => a.Label).ThenBy(a => a.Id)
            .Select(a => new MobileUserAddressDto(a.Id, a.Label, a.Address, a.Lat, a.Lng)).ToListAsync();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:int}/addresses")]
    public async Task<ActionResult<MobileUserAddressDto>> AddAddress(int id, MobileUserAddressRequest req)
    {
        if (!await Db.MobileUsers.AnyAsync(m => m.Id == id)) return NotFound();
        var a = new MobileUserAddress { MobileUserId = id, CreatedAt = DateTime.UtcNow };
        req.ApplyTo(a);
        Db.MobileUserAddresses.Add(a);
        await Db.SaveChangesAsync();
        return new MobileUserAddressDto(a.Id, a.Label, a.Address, a.Lat, a.Lng);
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}/addresses/{addressId:int}")]
    public async Task<IActionResult> UpdateAddress(int id, int addressId, MobileUserAddressRequest req)
    {
        var a = await Db.MobileUserAddresses.FirstOrDefaultAsync(x => x.Id == addressId && x.MobileUserId == id);
        if (a is null) return NotFound();
        req.ApplyTo(a);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}/addresses/{addressId:int}")]
    public async Task<IActionResult> DeleteAddress(int id, int addressId) =>
        await Db.MobileUserAddresses.Where(x => x.Id == addressId && x.MobileUserId == id).ExecuteDeleteAsync() == 0
            ? NotFound() : NoContent();
}

public record MobileUserDto(
    int Id, string Phone, string Name, string Surname, string? Email, bool HasPassword, DateTime? PhoneVerifiedAt,
    bool Blocked, bool Active, DateTime? LastLoginAt, int? PhoneNumberId, int? ClientId, string? Client,
    int AddressCount, DateTime CreatedAt, DateTime? UpdatedAt)
{
    public static readonly System.Linq.Expressions.Expression<Func<MobileUser, MobileUserDto>> Projection =
        m => new MobileUserDto(m.Id, m.Phone, m.Name, m.Surname, m.Email, m.PasswordHash != null, m.PhoneVerifiedAt,
            m.Blocked, m.Active, m.LastLoginAt, m.PhoneNumberId, m.ClientId, m.Client!.Name,
            m.Addresses.Count, m.CreatedAt, m.UpdatedAt);
}

/// <param name="Password">Create: optional initial password. Update: changes the password only when sent.</param>
public record MobileUserRequest(
    [Required, MaxLength(30)] string Phone,
    [Required, MaxLength(100)] string Name,
    [Required, MaxLength(100)] string Surname,
    [MaxLength(200), EmailAddress] string? Email,
    [MinLength(8)] string? Password,
    int? ClientId,
    bool Blocked);

public record MobileUserAddressDto(int Id, string Label, string Address, decimal? Lat, decimal? Lng);

public record MobileUserAddressRequest(
    [Required, MaxLength(50)] string Label,
    [Required, MaxLength(300)] string Address,
    [Range(-90, 90)] decimal? Lat,
    [Range(-180, 180)] decimal? Lng)
{
    public void ApplyTo(MobileUserAddress a)
    {
        a.Label = Label.Trim();
        a.Address = Address.Trim();
        (a.Lat, a.Lng) = Lat is not null && Lng is not null ? (Lat, Lng) : (null, null);
    }
}
