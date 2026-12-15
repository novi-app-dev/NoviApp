using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Entities.History;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Moves finished rides (completed / cancelled / no-show) older than a number of days from the main database
/// to taxi_history, in batches. Safe to re-run: rides already in history are only deleted from the main database.
/// </summary>
public class RideArchiver(TaxiDbContext db, HistoryDbContext history, ILogger<RideArchiver> log)
{
    private const int BatchSize = 1000;

    public async Task<int> ArchiveAsync(int afterDays, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-afterDays);
        var total = 0;
        while (!ct.IsCancellationRequested)
        {
            var batch = await db.Rides.AsNoTracking()
                .Where(r => Ride.FinishedStatuses.Contains(r.Status) && (r.CompletedAt ?? r.CancelledAt) <= cutoff)
                .OrderBy(r => r.Id).Take(BatchSize)
                .Select(r => new RideHistory
                {
                    Id = r.Id, RideAt = r.PickupAt ?? r.CreatedAt, Status = r.Status, Source = r.Source,
                    CallId = r.CallId, CallAnsweredAt = r.CallAnsweredAt, PhoneNumberId = r.PhoneNumberId, Phone = r.PhoneNumber!.Phone,
                    ClientId = r.ClientId, ClientName = r.Client!.Name, CompanyId = r.CompanyId, CompanyName = r.Company!.Name,
                    PassengerName = r.PassengerName, PassengerPhone = r.PassengerPhone, Passengers = r.Passengers,
                    PickupAddress = r.PickupAddress, PickupLat = r.PickupLat, PickupLng = r.PickupLng,
                    DestinationAddress = r.DestinationAddress, DestinationLat = r.DestinationLat, DestinationLng = r.DestinationLng,
                    PickupAt = r.PickupAt, RouteDistanceKm = r.RouteDistanceKm, RouteDurationMin = r.RouteDurationMin,
                    TariffId = r.TariffId, TariffName = r.Tariff.Name,
                    PaymentTypeId = r.PaymentTypeId, PaymentTypeName = r.PaymentType!.Name,
                    DiscountPercent = r.DiscountPercent, SignatureRequired = r.SignatureRequired,
                    EstimatedPriceMin = r.EstimatedPriceMin, EstimatedPriceMax = r.EstimatedPriceMax,
                    FinalPrice = r.FinalPrice, FinalDistanceKm = r.FinalDistanceKm, WaitMinutes = r.WaitMinutes,
                    CommissionPercent = r.CommissionPercent, AssignDistanceM = r.AssignDistanceM,
                    FullPrice = r.FullPrice, DiscountAmount = r.DiscountAmount, VatPercent = r.VatPercent,
                    VatAmount = r.VatAmount, NetPrice = r.NetPrice, CommissionAmount = r.CommissionAmount,
                    DriverMonthlyPayment = r.DriverMonthlyPayment,
                    ZoneId = r.ZoneId, ZoneName = r.Zone!.Title, StandId = r.StandId, StandName = r.Stand!.Title,
                    DriverId = r.DriverId, DriverName = r.Driver == null ? null : r.Driver.Name + " " + r.Driver.Surname,
                    DriverNumber = r.Driver!.DriverNumber, VehicleId = r.VehicleId, VehicleRegistration = r.Vehicle!.Registration,
                    AssignedAt = r.AssignedAt, ArrivedAt = r.ArrivedAt, PickedUpAt = r.PickedUpAt, CompletedAt = r.CompletedAt,
                    CancelledAt = r.CancelledAt, CancelledById = r.CancelledById,
                    CancelledByName = db.Users.Where(u => u.Id == r.CancelledById).Select(u => u.FullName).FirstOrDefault(),
                    CancelReason = r.CancelReason, Note = r.Note, MailLanguage = r.MailLanguage, MobileUserId = r.MobileUserId,
                    SpecialRequests = r.Categories.Select(c => c.Category.Name).ToArray(),
                    Stops = r.Stops.OrderBy(s => s.Position).Select(s => s.Address).ToArray(),
                    CreatedById = r.CreatedById,
                    CreatedByName = db.Users.Where(u => u.Id == r.CreatedById).Select(u => u.FullName).FirstOrDefault(),
                    CreatedAt = r.CreatedAt, UpdatedById = r.UpdatedById,
                    UpdatedByName = db.Users.Where(u => u.Id == r.UpdatedById).Select(u => u.FullName).FirstOrDefault(),
                    UpdatedAt = r.UpdatedAt
                })
                .ToListAsync(ct);
            if (batch.Count == 0) break;

            foreach (var month in batch.Select(r => new DateTime(r.RideAt.Year, r.RideAt.Month, 1, 0, 0, 0, DateTimeKind.Utc)).Distinct())
                await EnsurePartitionAsync(month, ct);

            // a previous run may have copied some of them and stopped before deleting
            var ids = batch.Select(r => r.Id).ToList();
            var already = (await history.Rides.Where(h => ids.Contains(h.Id)).Select(h => h.Id).ToListAsync(ct)).ToHashSet();
            var now = DateTime.UtcNow;
            foreach (var r in batch.Where(r => !already.Contains(r.Id)))
            {
                r.ArchivedAt = now;
                history.Rides.Add(r);
            }
            await history.SaveChangesAsync(ct);
            history.ChangeTracker.Clear();

            await db.Rides.Where(r => ids.Contains(r.Id)).ExecuteDeleteAsync(ct); // ride_categories cascade
            total += batch.Count;
        }
        log.LogInformation("Archived {Count} rides finished before {Cutoff:u}", total, cutoff);
        return total;
    }

    private async Task EnsurePartitionAsync(DateTime month, CancellationToken ct)
    {
        var name = $"ride_history_{month:yyyy_MM}";
        var from = month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var to = month.AddMonths(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // identifiers can't be parameters; all parts are generated from a date here, never from user input
#pragma warning disable EF1002
        await history.Database.ExecuteSqlRawAsync(
            $"CREATE TABLE IF NOT EXISTS {name} PARTITION OF ride_history FOR VALUES FROM ('{from} 00:00:00+00') TO ('{to} 00:00:00+00')", ct);
#pragma warning restore EF1002
    }
}

/// <summary>Runs <see cref="RideArchiver"/> at startup and then every 24 hours (RideArchive:AfterDays, default 90).</summary>
public class RideArchiveService(IServiceScopeFactory scopes, IConfiguration config, ILogger<RideArchiveService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<RideArchiver>()
                    .ArchiveAsync(config.GetValue("RideArchive:AfterDays", 90), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Ride archiving failed");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
