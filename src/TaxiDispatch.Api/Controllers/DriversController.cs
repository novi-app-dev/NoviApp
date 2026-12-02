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
/// Drivers are deactivated, never deleted. Everyone logged in can read; Supervisor/Administrator can change.
/// Payment info: /api/drivers/{id}/payment-info, licences and permits: /api/drivers/{id}/documents.
/// </summary>
public class DriversController(TaxiDbContext db, PhoneNormalizer phones, IPasswordHasher<Driver> hasher)
    : ApiControllerBase(db)
{
    /// <param name="search">part of name, surname or phone, or the exact driver number</param>
    /// <param name="categoryId">only drivers with this category</param>
    [HttpGet]
    public async Task<PagedResult<DriverDto>> GetAll(string? search, int? companyId, int? categoryId,
        bool includeInactive = false, int page = 1, int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 500);
        page = Math.Max(page, 1);
        var q = Db.Drivers.AsQueryable();
        if (!includeInactive) q = q.Where(d => d.Active);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(d => EF.Functions.ILike(d.Name, $"%{search}%") || EF.Functions.ILike(d.Surname, $"%{search}%")
                          || d.Phone.Contains(search) || d.DriverNumber == search.Trim());
        if (companyId is not null) q = q.Where(d => d.CompanyId == companyId);
        if (categoryId is not null) q = q.Where(d => d.Categories.Any(c => c.CategoryId == categoryId));
        var total = await q.CountAsync();
        var items = await q.OrderBy(d => d.Surname).ThenBy(d => d.Name).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(DriverDto.Projection).ToListAsync();
        return new(items, total, page, pageSize);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<DriverDto>> Get(int id) =>
        await Db.Drivers.Where(d => d.Id == id).Select(DriverDto.Projection).FirstOrDefaultAsync()
            is { } dto ? dto : NotFound();

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost]
    public async Task<ActionResult<DriverDto>> Create(DriverRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (await CheckVehicleAsync(req.DefaultVehicleId) is { } vehicleError) return vehicleError;
        var d = new Driver { CreatedById = userId, CreatedAt = DateTime.UtcNow };
        if (req.ApplyTo(d, phones) is { } error) return error;
        if (!string.IsNullOrEmpty(req.Password)) d.PasswordHash = hasher.HashPassword(d, req.Password);
        Db.Drivers.Add(d);
        await Db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = d.Id }, (await Get(d.Id)).Value);
    }

    /// <summary>Password is changed only when a new one is sent.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, DriverRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var d = await Db.Drivers.FindAsync(id);
        if (d is null) return NotFound();
        if (d.DefaultVehicleId != req.DefaultVehicleId && await CheckVehicleAsync(req.DefaultVehicleId) is { } vehicleError)
            return vehicleError;
        if (req.ApplyTo(d, phones) is { } error) return error;
        if (!string.IsNullOrEmpty(req.Password))
        {
            d.PasswordHash = hasher.HashPassword(d, req.Password);
            d.FailedLogins = 0; // a new password also ends a driver app lockout
            d.LockedUntil = null;
        }
        d.UpdatedById = userId;
        d.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>The default vehicle must exist and be active (several drivers may share it).</summary>
    private async Task<ObjectResult?> CheckVehicleAsync(int? vehicleId) =>
        vehicleId is null || await Db.Vehicles.AnyAsync(v => v.Id == vehicleId && v.Active)
            ? null
            : Problem(statusCode: 400, title: "Default vehicle does not exist or is not active");

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:int}/deactivate")]
    public async Task<IActionResult> Deactivate(int id)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var d = await Db.Drivers.FindAsync(id);
        if (d is null) return NotFound();
        if (d.Active)
        {
            d.Active = false;
            d.DeactivatedById = userId;
            d.DeactivatedAt = DateTime.UtcNow;
            await Db.SaveChangesAsync();
        }
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpPost("{id:int}/activate")]
    public async Task<IActionResult> Activate(int id)
    {
        if (await ActingUserIdAsync() is null) return NoActingUser();
        var d = await Db.Drivers.FindAsync(id);
        if (d is null) return NotFound();
        d.Active = true;
        d.DeactivatedById = null;
        d.DeactivatedAt = null;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    // ---- photo ----

    public const int MaxPhotoBytes = 1024 * 1024;

    [HttpGet("{id:int}/photo")]
    public async Task<IActionResult> GetPhoto(int id)
    {
        var photo = await Db.Drivers.Where(d => d.Id == id).Select(d => d.Photo).FirstOrDefaultAsync();
        if (photo is null) return NotFound();
        Response.Headers.CacheControl = "private, no-cache";
        return File(photo, PhotoType(photo) ?? "application/octet-stream");
    }

    /// <summary>Replaces the photo (multipart field "file"; JPEG / PNG / WebP, at most 1 MB).</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}/photo")]
    [RequestSizeLimit(MaxPhotoBytes + 64 * 1024)]
    public async Task<IActionResult> SetPhoto(int id, IFormFile file)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Drivers.AnyAsync(d => d.Id == id)) return NotFound();
        if (file.Length is 0 or > MaxPhotoBytes) return BadPhoto();
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        if (PhotoType(bytes) is null) return BadPhoto();
        await Db.Drivers.Where(d => d.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Photo, bytes).SetProperty(d => d.UpdatedById, userId).SetProperty(d => d.UpdatedAt, DateTime.UtcNow));
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpDelete("{id:int}/photo")]
    public async Task<IActionResult> DeletePhoto(int id)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        return await Db.Drivers.Where(d => d.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Photo, (byte[]?)null).SetProperty(d => d.UpdatedById, userId)
            .SetProperty(d => d.UpdatedAt, DateTime.UtcNow)) == 0 ? NotFound() : NoContent();
    }

    private ObjectResult BadPhoto() => Problem(statusCode: 400, title: "Photo must be a JPEG, PNG or WebP image of at most 1 MB");

    /// <summary>Image type from the first bytes; null = not an accepted image.</summary>
    public static string? PhotoType(byte[] b) =>
        b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "image/jpeg"
        : b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 ? "image/png"
        : b.Length >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46
            && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50 ? "image/webp"
        : null;

    // ---- driver categories (only categories of type Driver) ----

    [HttpGet("{id:int}/categories")]
    public async Task<ActionResult<List<CategoryDto>>> GetCategories(int id)
    {
        if (!await Db.Drivers.AnyAsync(d => d.Id == id)) return NotFound();
        return await Db.DriverCategories.Where(dc => dc.DriverId == id)
            .Select(dc => dc.Category).OrderBy(c => c.Name)
            .Select(CategoryDto.Projection).ToListAsync();
    }

    /// <summary>Replaces the driver's categories with the given ids.</summary>
    [Authorize(Policy = Policies.Supervisor)]
    [HttpPut("{id:int}/categories")]
    public async Task<IActionResult> SetCategories(int id, List<int> categoryIds)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (!await Db.Drivers.AnyAsync(d => d.Id == id)) return NotFound();

        var wanted = categoryIds.Distinct().ToHashSet();
        var valid = await Db.Categories.CountAsync(c => wanted.Contains(c.Id) && c.TypeId == CategoryType.Driver);
        if (valid != wanted.Count)
            return Problem(statusCode: 400, title: "Only existing categories of type Driver can be assigned to a driver");

        var current = await Db.DriverCategories.Where(dc => dc.DriverId == id).ToListAsync();
        Db.DriverCategories.RemoveRange(current.Where(dc => !wanted.Contains(dc.CategoryId)));
        var existing = current.Select(dc => dc.CategoryId).ToHashSet();
        foreach (var categoryId in wanted.Where(cid => !existing.Contains(cid)))
            Db.DriverCategories.Add(new DriverCategory
            {
                DriverId = id, CategoryId = categoryId, CreatedById = userId, CreatedAt = DateTime.UtcNow
            });
        await Db.SaveChangesAsync();
        return NoContent();
    }
}

public record DriverDto(
    int Id, string Name, string Surname, string? DriverNumber, string Phone, string? Email, bool HasPassword, bool Blocked,
    int? CompanyId, string? Company, int? DefaultVehicleId, string? DefaultVehicle,
    string? Note, string? Address, DateOnly? Birthdate, decimal? CommissionPercent, bool MonthlyPayment, decimal? MonthlyFee,
    bool Active, int? DeactivatedById, DateTime? DeactivatedAt,
    int CreatedById, DateTime CreatedAt, int? UpdatedById, DateTime? UpdatedAt, bool HasPhoto)
{
    public static readonly System.Linq.Expressions.Expression<Func<Driver, DriverDto>> Projection =
        d => new DriverDto(d.Id, d.Name, d.Surname, d.DriverNumber, d.Phone, d.Email, d.PasswordHash != null, d.Blocked,
            d.CompanyId, d.Company!.Name, d.DefaultVehicleId, d.DefaultVehicle!.Registration, d.Note, d.Address, d.Birthdate,
            d.CommissionPercent, d.MonthlyPayment, d.MonthlyFee,
            d.Active, d.DeactivatedById, d.DeactivatedAt,
            d.CreatedById, d.CreatedAt, d.UpdatedById, d.UpdatedAt, d.Photo != null);
}

/// <param name="Password">Create: optional initial password. Update: changes the password only when sent.</param>
/// <param name="CommissionPercent">Company share of this driver's ride prices; null = the global default (Admin → Settings).</param>
public record DriverRequest(
    [Required, MaxLength(100)] string Name,
    [Required, MaxLength(100)] string Surname,
    [MaxLength(20)] string? DriverNumber,
    [Required, MaxLength(30)] string Phone,
    [MaxLength(200), EmailAddress] string? Email,
    [MinLength(8)] string? Password,
    bool Blocked,
    int? CompanyId,
    int? DefaultVehicleId,
    string? Note,
    [MaxLength(300)] string? Address,
    DateOnly? Birthdate,
    [Range(0, 100)] decimal? CommissionPercent = null,
    bool MonthlyPayment = false,
    [Range(0, 100000)] decimal? MonthlyFee = null)
{
    /// <summary>Copies the fields (not the password); returns a 400 result when the phone number is not valid.</summary>
    public ActionResult? ApplyTo(Driver d, PhoneNormalizer phones)
    {
        var phone = phones.Normalize(Phone);
        if (phone is null) return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Phone is not a valid number" });
        if (MonthlyFee is not null && !MonthlyPayment)
            return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "A monthly amount needs the monthly payment option" });
        d.Name = Name;
        d.Surname = Surname;
        d.DriverNumber = string.IsNullOrWhiteSpace(DriverNumber) ? null : DriverNumber.Trim();
        d.Phone = phone;
        d.Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim();
        d.Blocked = Blocked;
        d.CompanyId = CompanyId;
        d.DefaultVehicleId = DefaultVehicleId;
        d.Note = Note;
        d.Address = Address;
        d.Birthdate = Birthdate;
        d.CommissionPercent = CommissionPercent;
        d.MonthlyPayment = MonthlyPayment;
        d.MonthlyFee = MonthlyPayment ? MonthlyFee : null;
        return null;
    }
}
