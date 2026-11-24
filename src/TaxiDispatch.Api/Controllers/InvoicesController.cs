using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Invoicing;

namespace TaxiDispatch.Api.Controllers;

/// <summary>
/// Invoices of completed rides (any staff): POST issues the ride's invoice once (again = the same invoice), GET pdf
/// renders it in the caller's language. Settings (issuer, logo, VAT %, number prefix, due days): read Supervisor, write Admin.
/// </summary>
public class InvoicesController(TaxiDbContext db, InvoiceService invoices) : ApiControllerBase(db)
{
    internal const string PdfType = "application/pdf";

    /// <summary>The ride's invoice, issued now when it has none yet.</summary>
    [HttpPost("ride/{rideId:long}")]
    public async Task<ActionResult<InvoiceDto>> Issue(long rideId, CancellationToken ct)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var r = await invoices.IssueAsync(rideId, userId, ct);
        return r.Invoice is { } i ? InvoiceDto.From(i) : Problem(statusCode: r.Status, title: r.Error);
    }

    /// <summary>The ride's invoice if it was issued (404 = none yet).</summary>
    [HttpGet("ride/{rideId:long}")]
    public async Task<ActionResult<InvoiceDto>> ForRide(long rideId) =>
        await Db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.RideId == rideId) is { } i ? InvoiceDto.From(i) : NotFound();

    [HttpGet("{id:int}/pdf")]
    public async Task<IActionResult> Pdf(int id, CancellationToken ct)
    {
        if (await Db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct) is not { } invoice) return NotFound();
        return File(await invoices.PdfAsync(invoice, Languages.FromRequest(HttpContext), ct), PdfType, FileName(invoice));
    }

    internal static string FileName(Invoice i) => $"invoice-{StatementsController.FileName(i.Number)}.pdf";

    // ---- settings ----

    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("settings")]
    public async Task<InvoiceSettingsDto> GetSettings() =>
        InvoiceSettingsDto.From(await Db.InvoiceSetup.AsNoTracking().FirstOrDefaultAsync() ?? new InvoiceSettings());

    [Authorize(Policy = Policies.Admin)]
    [HttpPut("settings")]
    public async Task<IActionResult> SetSettings(InvoiceSettingsRequest req)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        var s = await Db.InvoiceSetup.FirstOrDefaultAsync();
        if (s is null) Db.InvoiceSetup.Add(s = new InvoiceSettings());
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        s.IssuerName = Clean(req.IssuerName);
        s.Address = Clean(req.Address);
        s.PostCity = Clean(req.PostCity);
        s.TaxId = Clean(req.TaxId);
        s.VatId = Clean(req.VatId);
        s.RegistrationNumber = Clean(req.RegistrationNumber);
        s.Iban = Clean(req.Iban)?.Replace(" ", "").ToUpperInvariant();
        s.Bank = Clean(req.Bank);
        s.Swift = Clean(req.Swift)?.ToUpperInvariant();
        s.Phone = Clean(req.Phone);
        s.Email = Clean(req.Email);
        s.Web = Clean(req.Web);
        s.FooterText = Clean(req.FooterText);
        s.VatPercent = req.VatPercent;
        s.NumberPrefix = req.NumberPrefix?.Trim() ?? "";
        s.DueDays = req.DueDays;
        s.UpdatedById = userId;
        s.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Supervisor)]
    [HttpGet("settings/logo")]
    public async Task<IActionResult> GetLogo() =>
        await Db.InvoiceSetup.AsNoTracking().Select(s => new { s.Logo, s.LogoContentType }).FirstOrDefaultAsync() is { Logo: { } bytes } l
            ? File(bytes, l.LogoContentType ?? "image/png")
            : NotFound();

    /// <summary>PNG or JPEG up to 500 KB (checked by magic bytes), multipart field "file".</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("settings/logo")]
    [RequestSizeLimit(600_000)]
    public async Task<IActionResult> SetLogo(IFormFile file)
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        if (file.Length is 0 or > 500_000) return Problem(statusCode: 400, title: "The logo must be a PNG or JPEG of at most 500 KB");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var type = bytes is [0x89, 0x50, 0x4E, 0x47, ..] ? "image/png" : bytes is [0xFF, 0xD8, 0xFF, ..] ? "image/jpeg" : null;
        if (type is null) return Problem(statusCode: 400, title: "The logo must be a PNG or JPEG of at most 500 KB");
        var s = await Db.InvoiceSetup.FirstOrDefaultAsync();
        if (s is null) Db.InvoiceSetup.Add(s = new InvoiceSettings());
        (s.Logo, s.LogoContentType, s.UpdatedById, s.UpdatedAt) = (bytes, type, userId, DateTime.UtcNow);
        await Db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Policy = Policies.Admin)]
    [HttpDelete("settings/logo")]
    public async Task<IActionResult> DeleteLogo()
    {
        if (await ActingUserIdAsync() is not int userId) return NoActingUser();
        await Db.InvoiceSetup.ExecuteUpdateAsync(u => u.SetProperty(s => s.Logo, (byte[]?)null).SetProperty(s => s.LogoContentType, (string?)null)
            .SetProperty(s => s.UpdatedById, userId).SetProperty(s => s.UpdatedAt, DateTime.UtcNow));
        return NoContent();
    }
}

public record InvoiceDto(int Id, string Number, long RideId, int? CompanyId, string CustomerName, DateTime IssuedAt,
    decimal Net, decimal VatPercent, decimal Vat, decimal Gross)
{
    public static InvoiceDto From(Invoice i) =>
        new(i.Id, i.Number, i.RideId, i.CompanyId, i.CustomerName, i.IssuedAt, i.Net, i.VatPercent, i.Vat, i.Gross);
}

public record InvoiceSettingsDto(string? IssuerName, string? Address, string? PostCity, string? TaxId, string? VatId,
    string? RegistrationNumber, string? Iban, string? Bank, string? Swift, string? Phone, string? Email, string? Web,
    string? FooterText, decimal VatPercent, string NumberPrefix, int DueDays, bool HasLogo)
{
    public static InvoiceSettingsDto From(InvoiceSettings s) =>
        new(s.IssuerName, s.Address, s.PostCity, s.TaxId, s.VatId, s.RegistrationNumber, s.Iban, s.Bank, s.Swift, s.Phone,
            s.Email, s.Web, s.FooterText, s.VatPercent, s.NumberPrefix, s.DueDays, s.Logo != null);
}

public record InvoiceSettingsRequest(
    [MaxLength(200)] string? IssuerName,
    [MaxLength(200)] string? Address,
    [MaxLength(100)] string? PostCity,
    [MaxLength(40)] string? TaxId,
    [MaxLength(40)] string? VatId,
    [MaxLength(40)] string? RegistrationNumber,
    [MaxLength(40)] string? Iban,
    [MaxLength(200)] string? Bank,
    [MaxLength(40)] string? Swift,
    [MaxLength(40)] string? Phone,
    [MaxLength(100)] string? Email,
    [MaxLength(100)] string? Web,
    [MaxLength(1000)] string? FooterText,
    [Range(0, 50)] decimal VatPercent,
    [MaxLength(10)] string? NumberPrefix,
    [Range(0, 365)] int DueDays);
