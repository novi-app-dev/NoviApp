using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

/// <summary>Everything the dispatcher screen shows about a calling number.</summary>
public record CallerInfo(
    int PhoneNumberId, string Phone, string? Label,
    int CallCount, int SuccessCount, DateTime? FirstCallAt, DateTime? LastCallAt,
    CallerClient? Client, CallerCompany? Company, List<CategoryDto> SpecialRequests,
    int CompletedRides,
    bool AppUserHasEmail = false)
{
    /// <summary>False = unknown caller, show "Add name / assign to company".</summary>
    public bool IsKnown => Client is not null || Company is not null;
}

public record CallerClient(int Id, string Name, string? Address, string? Notes, bool IsVip, bool IsBlocked);

public record CallerCompany(int Id, string Name, string? ShortName, string? Category, string? Address, string? Notes,
    bool SignatureRequired, bool DelayedPayment, int? DefaultPaymentTypeId, string? DefaultPaymentType,
    int? DefaultTariffId, string? DefaultTariff, decimal? DiscountPercent);

public class CallerInfoService(TaxiDbContext db, HistoryDbContext history)
{
    public async Task<CallerInfo?> GetAsync(int phoneNumberId)
    {
        var p = await db.PhoneNumbers.AsNoTracking()
            .Where(x => x.Id == phoneNumberId)
            .Select(x => new
            {
                x.Id, x.Phone, x.Label, x.CallCount, x.SuccessCount, x.FirstCallAt, x.LastCallAt,
                Client = x.Client == null ? null
                    : new CallerClient(x.Client.Id, x.Client.Name, x.Client.Address, x.Client.Notes, x.Client.IsVip, x.Client.IsBlocked),
                // a number owned by a client shows the client's company, if any
                CompanyId = x.CompanyId ?? x.Client!.CompanyId
            })
            .FirstOrDefaultAsync();
        if (p is null) return null;

        CallerCompany? company = null;
        List<CategoryDto> requests = [];
        if (p.CompanyId is int companyId)
        {
            company = await db.Companies.AsNoTracking().Where(c => c.Id == companyId)
                .Select(c => new CallerCompany(c.Id, c.Name, c.ShortName, c.Category, c.Address, c.Notes,
                    c.SignatureRequired, c.DelayedPayment, c.DefaultPaymentTypeId, c.DefaultPaymentType!.Name,
                    c.DefaultTariffId, c.DefaultTariff!.Name, c.DiscountPercent))
                .FirstOrDefaultAsync();
            requests = await db.CompanyCategories.Where(cc => cc.CompanyId == companyId)
                .Select(cc => cc.Category).OrderBy(c => c.TypeId).ThenBy(c => c.Name)
                .Select(CategoryDto.Projection).ToListAsync();
        }

        // completed rides from this number: ordered from it (call) or with it as passenger phone, plus the archive
        // (by the caller's number, the indexed column there)
        var completed = await db.Rides.CountAsync(r => r.Status == RideStatus.Completed
            && (r.PhoneNumberId == p.Id || r.PassengerPhone == p.Phone));
        completed += await history.Rides.CountAsync(r => r.Status == RideStatus.Completed && r.Phone == p.Phone);

        // an app customer with this number gets the ride-end email (order form: email language)
        var appUserHasEmail = await db.MobileUsers.AnyAsync(m => m.Active && !m.Blocked && m.Email != null && m.Email != ""
            && (m.PhoneNumberId == p.Id || m.Phone == p.Phone));

        return new CallerInfo(p.Id, p.Phone, p.Label, p.CallCount, p.SuccessCount, p.FirstCallAt, p.LastCallAt,
            p.Client, company, requests, completed, appUserHasEmail);
    }
}
