namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Vehicles are deactivated (active = false + deactivated_by/at), not deleted.
/// Several drivers may share one vehicle as their default (drivers.default_vehicle_id).
/// </summary>
public class Vehicle
{
    public int Id { get; set; }

    /// <summary>Upper case without spaces or dashes ("LJAB123"), unique.</summary>
    public string Registration { get; set; } = null!;

    /// <summary>Fleet / call number. Unique; NULL until assigned.</summary>
    public string? VehicleNumber { get; set; }

    public string Make { get; set; } = null!;
    public string Model { get; set; } = null!;
    public string? Color { get; set; }
    public short? Year { get; set; }

    /// <summary>Passenger seats.</summary>
    public short Seats { get; set; }

    public string? Vin { get; set; }

    /// <summary>Owner company (own fleet or partner).</summary>
    public int? CompanyId { get; set; }
    public Company? Company { get; set; }

    public bool Blocked { get; set; }
    public string? Note { get; set; }

    public bool Active { get; set; } = true;
    public int? DeactivatedById { get; set; }
    public DateTime? DeactivatedAt { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<VehicleCategory> Categories { get; set; } = [];
}

/// <summary>Which vehicle categories (type Vehicle) a vehicle has: 'Station wagon', '7 seats'...</summary>
public class VehicleCategory
{
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}

public enum VehicleDocumentType
{
    Registration,
    Insurance,
    TechnicalInspection,
    TaxiLicence
}

/// <summary>Database values of <see cref="VehicleDocumentType"/> (snake_case, matches chk_vehicle_documents_type).</summary>
public static class VehicleDocumentTypes
{
    public static string ToDb(VehicleDocumentType t) => t switch
    {
        VehicleDocumentType.Registration => "registration",
        VehicleDocumentType.Insurance => "insurance",
        VehicleDocumentType.TechnicalInspection => "technical_inspection",
        _ => "taxi_licence"
    };

    public static VehicleDocumentType FromDb(string v) => v switch
    {
        "registration" => VehicleDocumentType.Registration,
        "insurance" => VehicleDocumentType.Insurance,
        "technical_inspection" => VehicleDocumentType.TechnicalInspection,
        _ => VehicleDocumentType.TaxiLicence
    };
}

/// <summary>Registration certificate, insurance, technical inspection, taxi licence. Old documents stay as history.</summary>
public class VehicleDocument
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    public VehicleDocumentType DocumentType { get; set; }
    public string DocumentNumber { get; set; } = null!;
    public string? IssuedBy { get; set; }
    public DateOnly? IssuedOn { get; set; }
    public DateOnly ValidUntil { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
