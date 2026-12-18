using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Data;

/// <summary>
/// Table and column names are snake_case (UseSnakeCaseNamingConvention in Program.cs),
/// so raw SQL and check constraints below use names like phone_numbers.call_count.
/// </summary>
public class TaxiDbContext(DbContextOptions<TaxiDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    /// <summary>ASP.NET Data Protection keys (encrypt the mail server password); kept in the database so a rebuild keeps them.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<MailSettings> MailSetup => Set<MailSettings>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RideStatusInfo> RideStatuses => Set<RideStatusInfo>();
    public DbSet<MobileUser> MobileUsers => Set<MobileUser>();
    public DbSet<MobileUserAddress> MobileUserAddresses => Set<MobileUserAddress>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PaymentType> PaymentTypes => Set<PaymentType>();
    public DbSet<Tariff> Tariffs => Set<Tariff>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<CategoryType> CategoryTypes => Set<CategoryType>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<CompanyCategory> CompanyCategories => Set<CompanyCategory>();
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<PhoneNumber> PhoneNumbers => Set<PhoneNumber>();
    public DbSet<Call> Calls => Set<Call>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<DriverCategory> DriverCategories => Set<DriverCategory>();
    public DbSet<DriverPaymentInfo> DriverPaymentInfos => Set<DriverPaymentInfo>();
    public DbSet<DriverDocument> DriverDocuments => Set<DriverDocument>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<VehicleCategory> VehicleCategories => Set<VehicleCategory>();
    public DbSet<VehicleDocument> VehicleDocuments => Set<VehicleDocument>();
    public DbSet<Ride> Rides => Set<Ride>();
    public DbSet<RideCategory> RideCategories => Set<RideCategory>();
    public DbSet<RideStop> RideStops => Set<RideStop>();
    public DbSet<UnitPosition> UnitPositions => Set<UnitPosition>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<Branding> Branding => Set<Branding>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<RideEmail> RideEmails => Set<RideEmail>();
    public DbSet<RideRating> RideRatings => Set<RideRating>();
    public DbSet<ChatBot> ChatBots => Set<ChatBot>();
    public DbSet<ChatSession> ChatSessions => Set<ChatSession>();
    /// <summary>The one invoice settings row (id 1).</summary>
    public DbSet<InvoiceSettings> InvoiceSetup => Set<InvoiceSettings>();
    public DbSet<DocumentSnooze> DocumentSnoozes => Set<DocumentSnooze>();
    public DbSet<DriverMessage> DriverMessages => Set<DriverMessage>();
    public DbSet<CannedMessage> CannedMessages => Set<CannedMessage>();
    public DbSet<MessageBroadcast> MessageBroadcasts => Set<MessageBroadcast>();
    public DbSet<DriverShift> DriverShifts => Set<DriverShift>();
    public DbSet<UnitState> UnitStates => Set<UnitState>();
    public DbSet<RideOffer> RideOffers => Set<RideOffer>();
    public DbSet<Poi> Pois => Set<Poi>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<Stand> Stands => Set<Stand>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<MobileUser>(e =>
        {
            e.Property(x => x.Phone).HasMaxLength(20);
            e.HasIndex(x => x.Phone).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Surname).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(200);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(255);
            e.Property(x => x.Active).HasDefaultValue(true);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne(x => x.PhoneNumber).WithMany().HasForeignKey(x => x.PhoneNumberId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<MobileUserAddress>(e =>
        {
            e.Property(x => x.Label).HasMaxLength(50);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Lat).HasPrecision(9, 6);
            e.Property(x => x.Lng).HasPrecision(9, 6);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne(x => x.MobileUser).WithMany(x => x.Addresses).HasForeignKey(x => x.MobileUserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RideStatusInfo>(e =>
        {
            e.ToTable("ride_statuses", t => t.HasCheckConstraint("chk_ride_statuses_color", "color ~ '^[0-9A-F]{6}$'"));
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Color).HasMaxLength(6);
            e.HasData(
                new RideStatusInfo { Id = 0, Name = "New customer", Color = "FFFFFF" },
                new RideStatusInfo { Id = 1, Name = "Assigning unit", Color = "D3D3D3" },
                new RideStatusInfo { Id = 2, Name = "Drive to target", Color = "D8BFD8" },
                new RideStatusInfo { Id = 3, Name = "Driving target", Color = "B0E0E6" },
                new RideStatusInfo { Id = 4, Name = "Target done", Color = "90EE90" },
                new RideStatusInfo { Id = 5, Name = "Nocustomer", Color = "FFA07A" },
                new RideStatusInfo { Id = 6, Name = "Cancelled", Color = "FFD700" },
                new RideStatusInfo { Id = 7, Name = "Unprocessed", Color = "FF4500" },
                new RideStatusInfo { Id = 8, Name = "Deleted", Color = "000000" });
        });

        b.Entity<Role>(e =>
        {
            e.Property(x => x.Name).HasColumnName("role").HasMaxLength(50);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasData(
                new Role { Id = 1, Name = "Administrator", Description = "Full access, manages users, tariffs and payment types" },
                new Role { Id = 2, Name = "Supervisor", Description = "Manages companies and clients, sees reports" },
                new Role { Id = 3, Name = "Dispatcher", Description = "Answers calls, adds and edits phone numbers and clients" },
                new Role { Id = 4, Name = "Internal partner", Description = "Driver firm: sees its own cars, drivers and vehicles (and their rides when allowed)" },
                new Role { Id = 5, Name = "External partner", Description = "Customer company (e.g. a hotel): orders, edits and cancels its own rides" });
        });

        b.Entity<User>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(50);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.PasswordHash).HasMaxLength(255);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Extension).HasMaxLength(20);
            e.Property(x => x.Language).HasMaxLength(5).HasDefaultValue(Languages.Default);
            e.Property(x => x.Theme).HasMaxLength(10);
            e.HasIndex(x => x.Extension).IsUnique();
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DisabledById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_users_disabled",
                "(disabled_by_id IS NULL) = (disabled_at IS NULL)");
                t.HasCheckConstraint("chk_users_language", "language IN ('en', 'sl', 'de', 'sr')");
                t.HasCheckConstraint("chk_users_theme", "theme IN ('light', 'dark', 'taxi', 'contrast')");
            });
        });

        b.Entity<RefreshToken>(e =>
        {
            e.Property(x => x.TokenHash).HasMaxLength(64).IsFixedLength();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.FamilyId);
            e.HasIndex(x => x.ExpiresAt);
            e.HasIndex(x => x.UserId);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PaymentType>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(50);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.Name).IsUnique();
            e.HasData(
                new PaymentType { Id = 1, Code = "CASH", Name = "Cash", CallCenter = true, User = true },
                new PaymentType { Id = 2, Code = "CARD", Name = "Card", CallCenter = true, User = true },
                new PaymentType { Id = 3, Code = "INV", Name = "Invoice", CallCenter = true, User = false });
        });

        b.Entity<Tariff>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.StartFee).HasPrecision(10, 2);
            e.Property(x => x.PriceKm).HasPrecision(10, 2);
            e.Property(x => x.WaitTimeHour).HasPrecision(10, 2);
            e.Property(x => x.MinDistance).HasPrecision(8, 2);
            e.Property(x => x.PriceEstimationPercentageMargin).HasPrecision(5, 2);
            e.HasIndex(x => x.Name).IsUnique();
            // at most one default tariff
            e.HasIndex(x => x.IsDefault).IsUnique().HasFilter("is_default").HasDatabaseName("uq_tariffs_one_default");
            e.ToTable(t => t.HasCheckConstraint("chk_tariffs_margin",
                "price_estimation_percentage_margin BETWEEN 0 AND 100"));
        });

        b.Entity<Company>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ShortName).HasMaxLength(50);
            e.Property(x => x.Category).HasMaxLength(50);
            e.Property(x => x.CompanyType).HasMaxLength(10).HasConversion(
                v => v.ToString().ToLowerInvariant(),
                v => Enum.Parse<CompanyType>(v, true));
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.PostCode).HasMaxLength(10);
            e.Property(x => x.TaxId).HasMaxLength(20);
            e.HasIndex(x => x.TaxId);
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            e.Property(x => x.DefaultTaxRate).HasPrecision(5, 2);
            e.HasIndex(x => x.ShortName);
            e.HasOne(x => x.DefaultPaymentType).WithMany().HasForeignKey(x => x.DefaultPaymentTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.DefaultTariff).WithMany().HasForeignKey(x => x.DefaultTariffId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_companies_type", "company_type IN ('internal', 'external')");
                t.HasCheckConstraint("chk_companies_discount", "discount_percent BETWEEN 0 AND 100");
                t.HasCheckConstraint("chk_companies_tax", "taxable_entity = false OR default_tax_rate IS NOT NULL");
            });
        });

        b.Entity<CategoryType>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(50);
            e.HasIndex(x => x.Type).IsUnique();
            e.HasData(
                new CategoryType { Id = CategoryType.Driver, Type = "Driver" },
                new CategoryType { Id = CategoryType.Vehicle, Type = "Vehicle" });
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.TypeId, x.Name }).IsUnique();
            e.HasOne(x => x.Type).WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CompanyCategory>(e =>
        {
            e.HasKey(x => new { x.CompanyId, x.CategoryId });
            e.HasIndex(x => x.CategoryId);
            e.HasOne(x => x.Company).WithMany(x => x.Categories).HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Client>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Address).HasMaxLength(300);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PhoneNumber>(e =>
        {
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.Label).HasMaxLength(100);
            e.HasIndex(x => x.Phone).IsUnique().HasDatabaseName("uq_phone"); // the fast-lookup index
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("chk_phone_owner", "client_id IS NULL OR company_id IS NULL"));
        });

        b.Entity<Call>(e =>
        {
            e.HasIndex(x => x.CallAt); // monthly cleanup + reports
            e.HasIndex(x => new { x.PhoneNumberId, x.CallAt }).IsDescending(false, true); // history of a number
            e.HasOne(x => x.PhoneNumber).WithMany().HasForeignKey(x => x.PhoneNumberId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AnsweredById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Driver>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Surname).HasMaxLength(100);
            e.Property(x => x.DriverNumber).HasMaxLength(20);
            e.HasIndex(x => x.DriverNumber).IsUnique();
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.PasswordHash).HasMaxLength(255);
            e.Property(x => x.Address).HasMaxLength(300);
            e.HasIndex(x => x.Phone).IsUnique();
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => new { x.Surname, x.Name });
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.DefaultVehicle).WithMany().HasForeignKey(x => x.DefaultVehicleId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DeactivatedById).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CommissionPercent).HasPrecision(5, 2);
            e.Property(x => x.MonthlyFee).HasPrecision(10, 2);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_drivers_commission", "commission_percent BETWEEN 0 AND 100");
                t.HasCheckConstraint("chk_drivers_monthly_fee", "monthly_fee IS NULL OR (monthly_payment AND monthly_fee >= 0)");
                t.HasCheckConstraint("chk_drivers_deactivated",
                    "(deactivated_by_id IS NULL) = (deactivated_at IS NULL) AND active = (deactivated_at IS NULL)");
            });
        });

        b.Entity<DriverCategory>(e =>
        {
            e.HasKey(x => new { x.DriverId, x.CategoryId });
            e.HasIndex(x => x.CategoryId);
            e.HasOne(x => x.Driver).WithMany(x => x.Categories).HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<DriverPaymentInfo>(e =>
        {
            e.ToTable("driver_payment_info");
            e.Property(x => x.AccountHolder).HasMaxLength(200);
            e.Property(x => x.Iban).HasMaxLength(34);
            e.Property(x => x.Bic).HasMaxLength(11);
            e.Property(x => x.BankName).HasMaxLength(100);
            e.Property(x => x.TaxNumber).HasMaxLength(20);
            e.HasIndex(x => x.DriverId).IsUnique();
            e.HasOne(x => x.Driver).WithOne().HasForeignKey<DriverPaymentInfo>(x => x.DriverId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<DriverDocument>(e =>
        {
            e.Property(x => x.DocumentType).HasMaxLength(20).HasConversion(
                v => v == DriverDocumentType.DrivingLicence ? "driving_licence" : "taxi_permit",
                v => v == "driving_licence" ? DriverDocumentType.DrivingLicence : DriverDocumentType.TaxiPermit);
            e.Property(x => x.DocumentNumber).HasMaxLength(50);
            e.Property(x => x.LicenceCategories).HasMaxLength(50);
            e.Property(x => x.IssuedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.DocumentType, x.DocumentNumber }).IsUnique();
            e.HasIndex(x => x.DriverId);
            e.HasIndex(x => x.ValidUntil); // expiry warnings
            e.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_driver_documents_type", "document_type IN ('driving_licence', 'taxi_permit')");
                t.HasCheckConstraint("chk_driver_documents_dates", "issued_on IS NULL OR issued_on <= valid_until");
            });
        });

        b.Entity<Vehicle>(e =>
        {
            e.Property(x => x.Registration).HasMaxLength(20);
            e.Property(x => x.VehicleNumber).HasMaxLength(20);
            e.Property(x => x.Make).HasMaxLength(50);
            e.Property(x => x.Model).HasMaxLength(50);
            e.Property(x => x.Color).HasMaxLength(30);
            e.Property(x => x.Vin).HasMaxLength(17);
            e.HasIndex(x => x.Registration).IsUnique();
            e.HasIndex(x => x.VehicleNumber).IsUnique();
            e.HasIndex(x => x.Vin).IsUnique();
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DeactivatedById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_vehicles_deactivated",
                    "(deactivated_by_id IS NULL) = (deactivated_at IS NULL) AND active = (deactivated_at IS NULL)");
                t.HasCheckConstraint("chk_vehicles_year", "year IS NULL OR year BETWEEN 1950 AND 2100");
                t.HasCheckConstraint("chk_vehicles_seats", "seats BETWEEN 1 AND 20");
            });
        });

        b.Entity<VehicleCategory>(e =>
        {
            e.HasKey(x => new { x.VehicleId, x.CategoryId });
            e.HasIndex(x => x.CategoryId);
            e.HasOne(x => x.Vehicle).WithMany(x => x.Categories).HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<VehicleDocument>(e =>
        {
            e.Property(x => x.DocumentType).HasMaxLength(30).HasConversion(
                v => VehicleDocumentTypes.ToDb(v),
                v => VehicleDocumentTypes.FromDb(v));
            e.Property(x => x.DocumentNumber).HasMaxLength(50);
            e.Property(x => x.IssuedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.DocumentType, x.DocumentNumber }).IsUnique();
            e.HasIndex(x => x.VehicleId);
            e.HasIndex(x => x.ValidUntil); // expiry warnings
            e.HasOne(x => x.Vehicle).WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_vehicle_documents_type",
                    "document_type IN ('registration', 'insurance', 'technical_inspection', 'taxi_licence')");
                t.HasCheckConstraint("chk_vehicle_documents_dates", "issued_on IS NULL OR issued_on <= valid_until");
            });
        });

        b.Entity<Ride>(e =>
        {
            e.Property(x => x.Status).HasMaxLength(20).HasConversion<SnakeCaseEnumConverter<RideStatus>>();
            e.Property(x => x.Source).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<RideSource>>();
            e.Property(x => x.PassengerName).HasMaxLength(200);
            e.Property(x => x.PassengerPhone).HasMaxLength(20);
            e.Property(x => x.PickupAddress).HasMaxLength(300);
            e.Property(x => x.DestinationAddress).HasMaxLength(300);
            foreach (var p in new[] { nameof(Ride.PickupLat), nameof(Ride.PickupLng), nameof(Ride.DestinationLat), nameof(Ride.DestinationLng) })
                e.Property(p).HasPrecision(9, 6);
            e.Property(x => x.RouteDistanceKm).HasPrecision(8, 2);
            e.Property(x => x.FinalDistanceKm).HasPrecision(8, 2);
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            e.Property(x => x.CommissionPercent).HasPrecision(5, 2);
            e.Property(x => x.EstimatedPriceMin).HasPrecision(10, 2);
            e.Property(x => x.EstimatedPriceMax).HasPrecision(10, 2);
            e.Property(x => x.FinalPrice).HasPrecision(10, 2);
            foreach (var p in new[] { nameof(Ride.FullPrice), nameof(Ride.DiscountAmount), nameof(Ride.VatAmount),
                         nameof(Ride.NetPrice), nameof(Ride.CommissionAmount) })
                e.Property(p).HasPrecision(10, 2);
            e.Property(x => x.VatPercent).HasPrecision(5, 2);
            e.Property(x => x.CancelReason).HasMaxLength(300);
            e.Property(x => x.MailLanguage).HasMaxLength(2);
            e.Property(x => x.Version).IsRowVersion(); // maps to the xmin system column, no extra column

            // dispatcher board: only open rides, so this index stays small
            e.HasIndex(x => x.Status).HasFilter("status IN ('ordered', 'assigning', 'assigned', 'picked_up')").HasDatabaseName("ix_rides_open");
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.PickupAt);
            e.HasIndex(x => x.CompletedAt);

            e.HasOne(x => x.Call).WithMany().HasForeignKey(x => x.CallId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.PhoneNumber).WithMany().HasForeignKey(x => x.PhoneNumberId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.MobileUser).WithMany().HasForeignKey(x => x.MobileUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Tariff).WithMany().HasForeignKey(x => x.TariffId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.PaymentType).WithMany().HasForeignKey(x => x.PaymentTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Vehicle).WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Zone).WithMany().HasForeignKey(x => x.ZoneId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Stand).WithMany().HasForeignKey(x => x.StandId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CancelledById).OnDelete(DeleteBehavior.Restrict);

            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_rides_status", $"status IN ({SnakeCaseEnumConverter<RideStatus>.SqlList})");
                t.HasCheckConstraint("chk_rides_source", $"source IN ({SnakeCaseEnumConverter<RideSource>.SqlList})");
                t.HasCheckConstraint("chk_rides_passengers", "passengers BETWEEN 1 AND 20");
                t.HasCheckConstraint("chk_rides_prebook_alert", "prebook_alert_minutes IS NULL OR prebook_alert_minutes BETWEEN 0 AND 1440");
                t.HasCheckConstraint("chk_rides_discount", "discount_percent BETWEEN 0 AND 100");
                t.HasCheckConstraint("chk_rides_estimate", "estimated_price_min <= estimated_price_max");
                // the ride price exists only for a successful ride (a deleted ride keeps it); every other ride has only
                // the info price (estimate), which is kept separately and never overwritten
                t.HasCheckConstraint("chk_rides_final_price", "final_price IS NULL OR status IN ('completed', 'deleted')");
                t.HasCheckConstraint("chk_rides_assigned",
                    "status NOT IN ('assigning', 'assigned', 'picked_up', 'completed') OR (driver_id IS NOT NULL AND assigned_at IS NOT NULL)");
                t.HasCheckConstraint("chk_rides_picked_up",
                    "status NOT IN ('picked_up', 'completed') OR picked_up_at IS NOT NULL");
                t.HasCheckConstraint("chk_rides_completed", "status <> 'completed' OR completed_at IS NOT NULL");
                // Arrived (driver app) only once the ride is the driver's: cleared when it goes back to a new car
                t.HasCheckConstraint("chk_rides_arrived", "arrived_at IS NULL OR status NOT IN ('ordered', 'assigning')");
                t.HasCheckConstraint("chk_rides_cancelled",
                    "status NOT IN ('cancelled', 'no_show') OR cancelled_at IS NOT NULL");
                t.HasCheckConstraint("chk_rides_commission", "commission_percent BETWEEN 0 AND 100");
                // the payment breakdown belongs to the ride price: only on a completed (or later deleted) ride
                t.HasCheckConstraint("chk_rides_payment",
                    "(full_price IS NULL AND discount_amount IS NULL AND vat_percent IS NULL AND vat_amount IS NULL " +
                    "AND net_price IS NULL AND commission_amount IS NULL AND driver_monthly_payment IS NULL) " +
                    "OR status IN ('completed', 'deleted')");
                t.HasCheckConstraint("chk_rides_vat", "vat_percent BETWEEN 0 AND 100");
                t.HasCheckConstraint("chk_rides_assign_distance", "assign_distance_m >= 0");
                t.HasCheckConstraint("chk_rides_mail_language", "mail_language IN ('en', 'sl', 'de', 'sr')");
            });
        });

        b.Entity<RideRating>(e =>
        {
            e.ToTable("ride_ratings", t => t.HasCheckConstraint("chk_ride_ratings_stars",
                $"stars BETWEEN {RideRating.MinStars} AND {RideRating.MaxStars}"));
            e.Property(x => x.Comment).HasMaxLength(RideRating.MaxComment);
            e.HasIndex(x => x.RideId);
            e.HasIndex(x => x.RideEmailId).IsUnique();
            e.HasIndex(x => new { x.DriverId, x.CreatedAt });
            e.HasIndex(x => x.CreatedAt);
            e.HasOne(x => x.RideEmail).WithMany().HasForeignKey(x => x.RideEmailId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.RideId, x.ChatSessionId }).IsUnique().HasFilter("chat_session_id IS NOT NULL");
            e.HasOne(x => x.ChatSession).WithMany().HasForeignKey(x => x.ChatSessionId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ChatBot>(e =>
        {
            e.ToTable("chat_bots", t => t.HasCheckConstraint("chk_chat_bots_channel",
                $"channel IN ({SnakeCaseEnumConverter<ChatChannel>.SqlList})"));
            e.HasKey(x => x.Channel);
            e.Property(x => x.Channel).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<ChatChannel>>();
            e.Property(x => x.Token).HasMaxLength(2000);
            e.Property(x => x.AppSecret).HasMaxLength(2000);
            e.Property(x => x.WebhookSecret).HasMaxLength(64);
            e.Property(x => x.PhoneNumberId).HasMaxLength(50);
            e.Property(x => x.BotName).HasMaxLength(100);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasData(
                new ChatBot { Channel = ChatChannel.Telegram },
                new ChatBot { Channel = ChatChannel.Whatsapp },
                new ChatBot { Channel = ChatChannel.Viber });
        });

        b.Entity<ChatSession>(e =>
        {
            e.ToTable("chat_sessions", t =>
            {
                t.HasCheckConstraint("chk_chat_sessions_channel", $"channel IN ({SnakeCaseEnumConverter<ChatChannel>.SqlList})");
                t.HasCheckConstraint("chk_chat_sessions_state", $"state IN ({SnakeCaseEnumConverter<ChatState>.SqlList})");
                t.HasCheckConstraint("chk_chat_sessions_language", "language IN ('en', 'sl', 'de', 'sr')");
            });
            e.Property(x => x.Channel).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<ChatChannel>>();
            e.Property(x => x.State).HasMaxLength(20).HasConversion<SnakeCaseEnumConverter<ChatState>>();
            e.Property(x => x.ChatId).HasMaxLength(ChatSession.MaxChatId);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Language).HasMaxLength(2);
            e.Property(x => x.Draft).HasColumnType("jsonb");
            e.Property(x => x.LastStatusSent).HasMaxLength(20);
            e.HasIndex(x => new { x.Channel, x.ChatId }).IsUnique();
            e.HasIndex(x => x.RideId);
            e.HasOne(x => x.PhoneNumber).WithMany().HasForeignKey(x => x.PhoneNumberId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Ride).WithMany().HasForeignKey(x => x.RideId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<RideEmail>(e =>
        {
            e.Property(x => x.ToAddress).HasMaxLength(200);
            e.Property(x => x.Language).HasMaxLength(2);
            e.Property(x => x.Status).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<RideEmailStatus>>();
            e.Property(x => x.LastError).HasMaxLength(RideEmail.MaxErrorLength);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => x.RideId);
            // the sender's queue: pending rows that are due
            e.HasIndex(x => x.NextAttemptAt).HasFilter("status = 'pending'").HasDatabaseName("ix_ride_emails_pending");
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.MobileUser).WithMany().HasForeignKey(x => x.MobileUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_ride_emails_status", $"status IN ({SnakeCaseEnumConverter<RideEmailStatus>.SqlList})");
                t.HasCheckConstraint("chk_ride_emails_language", "language IN ('en', 'sl', 'de', 'sr')");
                t.HasCheckConstraint("chk_ride_emails_sent", "(status = 'sent') = (sent_at IS NOT NULL)");
            });
        });

        b.Entity<RideStop>(e =>
        {
            e.ToTable("ride_stops", t => t.HasCheckConstraint("chk_ride_stops_position", $"position BETWEEN 1 AND {RideStop.Max}"));
            e.HasKey(x => new { x.RideId, x.Position });
            e.HasOne(x => x.Ride).WithMany(x => x.Stops).HasForeignKey(x => x.RideId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Lat).HasPrecision(9, 6);
            e.Property(x => x.Lng).HasPrecision(9, 6);
        });

        b.Entity<RideCategory>(e =>
        {
            e.HasKey(x => new { x.RideId, x.CategoryId });
            e.HasIndex(x => x.CategoryId);
            e.HasOne(x => x.Ride).WithMany(x => x.Categories).HasForeignKey(x => x.RideId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Poi>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200);
            e.HasIndex(x => x.Title);
            e.HasIndex(x => new { x.Lat, x.Lng });              // closest places to a map click (GeoController.Nearby)
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.SetNull);
            e.ToTable(t => t.HasCheckConstraint("chk_pois_point", "lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180"));
        });

        b.Entity<DriverMessage>(e =>
        {
            e.Property(x => x.Direction).HasMaxLength(12).HasConversion<SnakeCaseEnumConverter<MessageDirection>>();
            e.Property(x => x.Text).HasMaxLength(DriverMessage.MaxLength);
            e.Property(x => x.SentAt).HasDefaultValueSql("now()");
            e.HasIndex(x => new { x.DriverId, x.Id });
            e.HasIndex(x => x.DriverId).HasFilter("direction = 'from_driver' AND read_at IS NULL")
                .HasDatabaseName("ix_driver_messages_unread");
            e.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.SentBy).WithMany().HasForeignKey(x => x.SentById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReadById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Ride>().WithMany().HasForeignKey(x => x.RideId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<MessageBroadcast>().WithMany().HasForeignKey(x => x.BroadcastId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_driver_messages_broadcast", "broadcast_id IS NULL OR direction = 'to_driver'");
                t.HasCheckConstraint("chk_driver_messages_direction", $"direction IN ({SnakeCaseEnumConverter<MessageDirection>.SqlList})");
                t.HasCheckConstraint("chk_driver_messages_text", "length(btrim(text)) > 0");
                // a driver's message has no sending user; a dispatcher's never has a reading user
                t.HasCheckConstraint("chk_driver_messages_users",
                    "(direction = 'to_driver' OR sent_by_id IS NULL) AND (direction = 'from_driver' OR read_by_id IS NULL)");
            });
        });

        b.Entity<MessageBroadcast>(e =>
        {
            e.Property(x => x.Audience).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<BroadcastAudience>>();
            e.Property(x => x.Text).HasMaxLength(DriverMessage.MaxLength);
            e.Property(x => x.SentAt).HasDefaultValueSql("now()");
            e.HasOne(x => x.SentBy).WithMany().HasForeignKey(x => x.SentById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("chk_message_broadcasts_audience",
                $"audience IN ({SnakeCaseEnumConverter<BroadcastAudience>.SqlList})"));
        });

        b.Entity<CannedMessage>(e =>
        {
            e.Property(x => x.Audience).HasMaxLength(12).HasConversion<SnakeCaseEnumConverter<CannedAudience>>();
            e.Property(x => x.Text).HasMaxLength(DriverMessage.MaxLength);
            e.HasIndex(x => new { x.Audience, x.Position });
            e.ToTable(t => t.HasCheckConstraint("chk_canned_messages_audience",
                $"audience IN ({SnakeCaseEnumConverter<CannedAudience>.SqlList})"));
        });

        b.Entity<DocumentSnooze>(e =>
        {
            e.Property(x => x.OwnerKind).HasMaxLength(10);
            e.Property(x => x.DocumentType).HasMaxLength(30);
            e.Property(x => x.DocumentNumber).HasMaxLength(50);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => new { x.UserId, x.OwnerKind, x.OwnerId, x.DocumentType }).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("chk_document_snoozes_kind", "owner_kind IN ('Driver', 'Vehicle')"));
        });

        b.Entity<Invoice>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(30);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => new { x.Year, x.Seq }).IsUnique();
            e.HasIndex(x => x.RideId).IsUnique();
            e.HasIndex(x => x.CompanyId);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.IssuedAt).HasDefaultValueSql("now()");
            e.Property(x => x.Gross).HasPrecision(10, 2);
            e.Property(x => x.Net).HasPrecision(10, 2);
            e.Property(x => x.Vat).HasPrecision(10, 2);
            e.Property(x => x.VatPercent).HasPrecision(5, 2);
            e.Property(x => x.Data).HasColumnType("jsonb").HasConversion(
                v => System.Text.Json.JsonSerializer.Serialize(v, JsonColumn.Options),
                v => System.Text.Json.JsonSerializer.Deserialize<InvoiceData>(v, JsonColumn.Options)!);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.IssuedById).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("chk_invoices_amounts", "net + vat = gross AND gross >= 0"));
        });

        b.Entity<InvoiceSettings>(e =>
        {
            e.ToTable("invoice_settings", t => t.HasCheckConstraint("chk_invoice_settings_single", "id = 1"));
            e.Property(x => x.Id).ValueGeneratedNever();
            foreach (var p in new[] { nameof(InvoiceSettings.IssuerName), nameof(InvoiceSettings.Address), nameof(InvoiceSettings.Bank) })
                e.Property(p).HasMaxLength(200);
            foreach (var p in new[] { nameof(InvoiceSettings.PostCity), nameof(InvoiceSettings.Email), nameof(InvoiceSettings.Web) })
                e.Property(p).HasMaxLength(100);
            foreach (var p in new[] { nameof(InvoiceSettings.TaxId), nameof(InvoiceSettings.VatId), nameof(InvoiceSettings.RegistrationNumber),
                         nameof(InvoiceSettings.Iban), nameof(InvoiceSettings.Swift), nameof(InvoiceSettings.Phone) })
                e.Property(p).HasMaxLength(40);
            e.Property(x => x.FooterText).HasMaxLength(1000);
            e.Property(x => x.VatPercent).HasPrecision(5, 2).HasDefaultValue(9.5m);
            e.Property(x => x.NumberPrefix).HasMaxLength(10).HasDefaultValue("");
            e.Property(x => x.DueDays).HasDefaultValue(15);
            e.Property(x => x.LogoContentType).HasMaxLength(30);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasData(new InvoiceSettings { Id = TaxiDispatch.Api.Entities.InvoiceSettings.SingletonId });
        });

        b.Entity<MailSettings>(e =>
        {
            e.ToTable("mail_settings", t =>
            {
                t.HasCheckConstraint("chk_mail_settings_single", "id = 1");
                t.HasCheckConstraint("chk_mail_settings_port", "port BETWEEN 1 AND 65535");
                t.HasCheckConstraint("chk_mail_settings_security", $"security IN ({SnakeCaseEnumConverter<MailSecurity>.SqlList})");
                t.HasCheckConstraint("chk_mail_settings_provider", $"provider IN ({SnakeCaseEnumConverter<MailProvider>.SqlList})");
            });
            e.Property(x => x.Provider).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<MailProvider>>();
            e.Property(x => x.ApiKey).HasMaxLength(2000);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Host).HasMaxLength(200);

            e.Property(x => x.Security).HasMaxLength(20).HasConversion<SnakeCaseEnumConverter<MailSecurity>>();
            e.Property(x => x.UserName).HasMaxLength(200);
            e.Property(x => x.Password).HasMaxLength(2000);
            e.Property(x => x.FromAddress).HasMaxLength(200);
            e.HasData(new MailSettings { Id = MailSettings.SingletonId });
        });

        b.Entity<Branding>(e =>
        {
            e.ToTable("branding", t =>
            {
                t.HasCheckConstraint("chk_branding_single", "id = 1");
                t.HasCheckConstraint("chk_branding_logo", "(logo IS NULL) = (logo_type IS NULL)");
                t.HasCheckConstraint("chk_branding_logo_dark", "(logo_dark IS NULL) = (logo_dark_type IS NULL)");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.LogoType).HasMaxLength(20);
            e.Property(x => x.LogoDarkType).HasMaxLength(20);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AppSetting>(e =>
        {
            e.ToTable("app_settings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(50);
            e.Property(x => x.Value).HasMaxLength(200);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasData(
                new AppSetting { Key = AppSetting.CommissionPercent, Value = "0" },
                // this customer's order form: only these fields on Tab / Enter (user's choice)
                new AppSetting { Key = AppSetting.OrderFormTabOrder, Value = "pickup,destination,note,company,submit" },
                // pre-booked rides: "send ahead" choices in the order form and the preselected one (user's values)
                new AppSetting { Key = AppSetting.PrebookAlertOptions, Value = "15,30,45,60" },
                new AppSetting { Key = AppSetting.PrebookAlertDefault, Value = "15" });
        });

        b.Entity<Zone>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(100);
            e.HasIndex(x => x.Title).IsUnique();
            e.Property(x => x.Polygon).HasPolygon();
            e.Property(x => x.BackupZone1Id).HasColumnName("backup_zone_1_id");
            e.Property(x => x.BackupZone2Id).HasColumnName("backup_zone_2_id");
            e.Property(x => x.BackupZone3Id).HasColumnName("backup_zone_3_id");
            e.Property(x => x.BackupZone4Id).HasColumnName("backup_zone_4_id");
            e.Property(x => x.BackupZone5Id).HasColumnName("backup_zone_5_id");
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            // deleting a zone just drops it from the other zones' backup lists
            e.HasOne<Zone>().WithMany().HasForeignKey(x => x.BackupZone1Id).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Zone>().WithMany().HasForeignKey(x => x.BackupZone2Id).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Zone>().WithMany().HasForeignKey(x => x.BackupZone3Id).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Zone>().WithMany().HasForeignKey(x => x.BackupZone4Id).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Zone>().WithMany().HasForeignKey(x => x.BackupZone5Id).OnDelete(DeleteBehavior.SetNull);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_zones_limits",
                    "(autodispatch_distance_limit IS NULL OR autodispatch_distance_limit >= 0) AND " +
                    "(driver_pickup_maximum_minutes IS NULL OR driver_pickup_maximum_minutes >= 0)");
                t.HasCheckConstraint("chk_zones_polygon", "jsonb_array_length(polygon) >= 3");
            });
        });

        b.Entity<Stand>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(100);
            e.HasIndex(x => x.Title).IsUnique();
            e.Property(x => x.LocationPolygon).HasPolygon();
            e.Property(x => x.AddressPolygon).HasPolygon();
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Stand>().WithMany().HasForeignKey(x => x.BackupStandId).OnDelete(DeleteBehavior.SetNull);
            e.ToTable(t => t.HasCheckConstraint("chk_stands_polygons",
                "jsonb_array_length(location_polygon) >= 3 AND jsonb_array_length(address_polygon) >= 3"));
        });

        // created PARTITION BY RANGE (recorded_at) in the AddUnitPositions migration's raw SQL;
        // daily partitions are created / dropped by UnitPollingService
        b.Entity<DriverShift>(e =>
        {
            e.Property(x => x.DeviceId).HasMaxLength(100);
            e.Property(x => x.EndReason).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<ShiftEndReason>>();
            e.Property(x => x.PauseSeconds).HasDefaultValue(0);
            e.Property(x => x.Earned).HasPrecision(10, 2);
            e.Property(x => x.Cash).HasPrecision(10, 2);
            e.Property(x => x.Card).HasPrecision(10, 2);
            e.Property(x => x.Invoice).HasPrecision(10, 2);
            e.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Vehicle).WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.DriverId, x.StartedAt });
            e.HasIndex(x => new { x.VehicleId, x.StartedAt });
            // one running shift per driver and per vehicle
            e.HasIndex(x => x.DriverId).IsUnique().HasFilter("ended_at IS NULL").HasDatabaseName("uq_driver_shifts_running_driver");
            e.HasIndex(x => x.VehicleId).IsUnique().HasFilter("ended_at IS NULL").HasDatabaseName("uq_driver_shifts_running_vehicle");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_driver_shifts_end_reason", $"end_reason IN ({SnakeCaseEnumConverter<ShiftEndReason>.SqlList})");
                t.HasCheckConstraint("chk_driver_shifts_ended",
                    "(ended_at IS NULL) = (end_reason IS NULL) AND (ended_at IS NULL OR ended_at >= started_at)");
                // an ended shift has no running pause (ending adds it to pause_seconds)
                t.HasCheckConstraint("chk_driver_shifts_pause", "ended_at IS NULL OR pause_started_at IS NULL");
            });
        });

        b.Entity<UnitState>(e =>
        {
            e.HasKey(x => x.VehicleId);
            e.Property(x => x.VehicleId).ValueGeneratedNever();
            e.Property(x => x.DeviceId).HasMaxLength(100);
            e.Property(x => x.Lat).HasPrecision(9, 6);
            e.Property(x => x.Lng).HasPrecision(9, 6);
            e.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
            e.HasOne(x => x.Vehicle).WithOne().HasForeignKey<UnitState>(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Ride>().WithMany().HasForeignKey(x => x.RideId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.DriverId).IsUnique().HasFilter("driver_id IS NOT NULL"); // a driver is in one car at a time
            e.ToTable(t => t.HasCheckConstraint("chk_unit_states_point",
                "(lat IS NULL) = (lng IS NULL) AND (lat IS NULL OR (lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180))"));
        });

        b.Entity<RideOffer>(e =>
        {
            e.Property(x => x.Answer).HasMaxLength(10).HasConversion<SnakeCaseEnumConverter<OfferAnswer>>();
            e.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Vehicle).WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.RideId);
            e.HasIndex(x => new { x.DriverId, x.OfferedAt });
            // one waiting offer per ride
            e.HasIndex(x => x.RideId, "uq_ride_offers_waiting").IsUnique().HasFilter("answer IS NULL").HasDatabaseName("uq_ride_offers_waiting");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_ride_offers_answer", $"answer IN ({SnakeCaseEnumConverter<OfferAnswer>.SqlList})");
                t.HasCheckConstraint("chk_ride_offers_answered",
                    "(answer IS NULL) = (answered_at IS NULL) AND (answered_at IS NULL OR answered_at >= offered_at)");
            });
        });

        b.Entity<UnitPosition>(e =>
        {
            e.HasKey(x => new { x.Id, x.RecordedAt }); // a partitioned table's PK must contain the partition key
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.Lat).HasPrecision(9, 6);
            e.Property(x => x.Lng).HasPrecision(9, 6);
            e.HasIndex(x => new { x.FeedUnitId, x.RecordedAt });
            e.HasIndex(x => new { x.VehicleId, x.RecordedAt });
            e.HasIndex(x => new { x.UnitTitle, x.RecordedAt }); // map route by car number
        });
    }
}
