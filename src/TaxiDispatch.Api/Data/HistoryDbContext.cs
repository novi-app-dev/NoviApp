using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Entities.History;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Data;

/// <summary>
/// The taxi_history database (connection string "TaxiHistoryDb"): archived rides, partitioned by month.
/// Migrations in Data/HistoryMigrations: dotnet ef migrations add &lt;Name&gt; --context HistoryDbContext -o Data/HistoryMigrations.
/// The table is created PARTITION BY RANGE (ride_at) in the migration's raw SQL; monthly partitions are created
/// by RideArchiver when needed.
/// </summary>
public class HistoryDbContext(DbContextOptions<HistoryDbContext> options) : DbContext(options)
{
    public DbSet<RideHistory> Rides => Set<RideHistory>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<RideHistory>(e =>
        {
            e.ToTable("ride_history");
            e.HasKey(x => new { x.Id, x.RideAt }); // a partitioned table's PK must contain the partition key
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Status).HasMaxLength(20).HasConversion<SnakeCaseEnumConverter<RideStatus>>();
            e.Property(x => x.Source).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<RideSource>>();
            e.Property(x => x.ZoneName).HasMaxLength(100);
            e.Property(x => x.MailLanguage).HasMaxLength(2);
            e.Property(x => x.StandName).HasMaxLength(100);
            foreach (var p in new[] { nameof(RideHistory.PickupLat), nameof(RideHistory.PickupLng),
                         nameof(RideHistory.DestinationLat), nameof(RideHistory.DestinationLng) })
                e.Property(p).HasPrecision(9, 6);
            foreach (var p in new[] { nameof(RideHistory.RouteDistanceKm), nameof(RideHistory.FinalDistanceKm) })
                e.Property(p).HasPrecision(8, 2);
            foreach (var p in new[] { nameof(RideHistory.EstimatedPriceMin), nameof(RideHistory.EstimatedPriceMax),
                         nameof(RideHistory.FinalPrice), nameof(RideHistory.FullPrice), nameof(RideHistory.DiscountAmount),
                         nameof(RideHistory.VatAmount), nameof(RideHistory.NetPrice), nameof(RideHistory.CommissionAmount) })
                e.Property(p).HasPrecision(10, 2);
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            e.Property(x => x.VatPercent).HasPrecision(5, 2);
            e.Property(x => x.CommissionPercent).HasPrecision(5, 2);
            e.HasIndex(x => x.CompanyId);
            e.HasIndex(x => x.DriverId);
            e.HasIndex(x => x.ClientId);
            e.HasIndex(x => x.Phone);
        });
    }
}
