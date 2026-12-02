namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Drivers are deactivated (active = false + deactivated_by/at), not deleted.
/// Blocked = temporarily gets no rides, independent of active.
/// </summary>
public class Driver
{
    public int Id { get; set; }
    public string Name { get; set; } = null!;
    public string Surname { get; set; } = null!;

    /// <summary>Call sign the dispatcher uses ("42"). Unique; NULL until assigned.</summary>
    public string? DriverNumber { get; set; }

    /// <summary>E.164, unique.</summary>
    public string Phone { get; set; } = null!;

    public string? Email { get; set; }

    /// <summary>Hash produced by PasswordHasher, never the plain password. NULL = no password set yet.</summary>
    public string? PasswordHash { get; set; }

    public bool Blocked { get; set; }

    /// <summary>Wrong PINs in a row on the driver login (POST /api/driver/login); reset on success.</summary>
    public int FailedLogins { get; set; }

    /// <summary>Driver login locked until then after <see cref="LoginLockout.MaxFailures"/> wrong PINs.</summary>
    public DateTime? LockedUntil { get; set; }

    /// <summary>Company the driver drives for (own fleet or partner).</summary>
    public int? CompanyId { get; set; }
    public Company? Company { get; set; }

    /// <summary>Car the driver usually drives. Several drivers may share one.</summary>
    public int? DefaultVehicleId { get; set; }
    public Vehicle? DefaultVehicle { get; set; }

    public string? Note { get; set; }
    public string? Address { get; set; }
    public DateOnly? Birthdate { get; set; }

    /// <summary>Company's share of this driver's ride prices, 0–100. NULL = the global default (app_settings CommissionPercent).</summary>
    public decimal? CommissionPercent { get; set; }

    /// <summary>The driver pays a fixed amount per month instead of a commission per ride (rides then save 0 %).</summary>
    public bool MonthlyPayment { get; set; }

    /// <summary>Monthly amount in € (only with <see cref="MonthlyPayment"/>).</summary>
    public decimal? MonthlyFee { get; set; }

    /// <summary>Photo (JPEG / PNG / WebP, at most 1 MB). Served by GET /api/drivers/{id}/photo, never in the DTO.</summary>
    public byte[]? Photo { get; set; }

    public bool Active { get; set; } = true;
    public int? DeactivatedById { get; set; }
    public DateTime? DeactivatedAt { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<DriverCategory> Categories { get; set; } = [];
}

/// <summary>Which driver categories (type Driver) a driver has: 'Speaks German'...</summary>
public class DriverCategory
{
    public int DriverId { get; set; }
    public Driver Driver { get; set; } = null!;

    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Bank and tax details of a driver, at most one row per driver.</summary>
public class DriverPaymentInfo
{
    public int Id { get; set; }
    public int DriverId { get; set; }
    public Driver Driver { get; set; } = null!;

    public string AccountHolder { get; set; } = null!;
    public string Iban { get; set; } = null!;
    public string? Bic { get; set; }
    public string? BankName { get; set; }

    /// <summary>Davčna številka.</summary>
    public string? TaxNumber { get; set; }

    /// <summary>Registered for VAT (davčni zavezanec).</summary>
    public bool VatPayer { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public enum DriverDocumentType
{
    DrivingLicence,
    TaxiPermit
}

/// <summary>Driving licences and taxi permits. Old documents stay as history.</summary>
public class DriverDocument
{
    public int Id { get; set; }
    public int DriverId { get; set; }
    public Driver Driver { get; set; } = null!;

    public DriverDocumentType DocumentType { get; set; }
    public string DocumentNumber { get; set; } = null!;

    /// <summary>Licence classes, e.g. "B, D1". Empty for permits.</summary>
    public string? LicenceCategories { get; set; }

    public string? IssuedBy { get; set; }
    public DateOnly? IssuedOn { get; set; }
    public DateOnly ValidUntil { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
