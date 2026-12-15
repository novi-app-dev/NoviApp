namespace TaxiDispatch.Api.Entities.History;

/// <summary>
/// A finished ride in the taxi_history database. Foreign keys can't cross databases, so it keeps the ids
/// AND the names as they were when the ride was archived. Partitioned by month on <see cref="RideAt"/>.
/// </summary>
public class RideHistory
{
    public long Id { get; set; }

    /// <summary>Partition key: pickup time (pickup_at, else created_at).</summary>
    public DateTime RideAt { get; set; }

    public RideStatus Status { get; set; }
    public RideSource Source { get; set; }

    public long? CallId { get; set; }
    public DateTime? CallAnsweredAt { get; set; }
    public int? PhoneNumberId { get; set; }
    public string? Phone { get; set; }
    public int? ClientId { get; set; }
    public string? ClientName { get; set; }
    public int? CompanyId { get; set; }
    public string? CompanyName { get; set; }

    public string? PassengerName { get; set; }
    public string? PassengerPhone { get; set; }
    public short Passengers { get; set; }

    public string PickupAddress { get; set; } = null!;
    public decimal? PickupLat { get; set; }
    public decimal? PickupLng { get; set; }
    public string? DestinationAddress { get; set; }
    public decimal? DestinationLat { get; set; }
    public decimal? DestinationLng { get; set; }
    public DateTime? PickupAt { get; set; }

    public decimal? RouteDistanceKm { get; set; }
    public int? RouteDurationMin { get; set; }

    public int TariffId { get; set; }
    public string TariffName { get; set; } = null!;
    public int? PaymentTypeId { get; set; }
    public string? PaymentTypeName { get; set; }
    public decimal? DiscountPercent { get; set; }
    public bool SignatureRequired { get; set; }

    public decimal? EstimatedPriceMin { get; set; }
    public decimal? EstimatedPriceMax { get; set; }
    public decimal? FinalPrice { get; set; }
    public decimal? FinalDistanceKm { get; set; }
    public int? WaitMinutes { get; set; }

    /// <summary>Company's share of the final price, 0–100, as frozen on completion.</summary>
    public decimal? CommissionPercent { get; set; }

    /// <summary>Payment breakdown as saved on completion (see Ride).</summary>
    public decimal? FullPrice { get; set; }
    public decimal? DiscountAmount { get; set; }
    public decimal? VatPercent { get; set; }
    public decimal? VatAmount { get; set; }
    public decimal? NetPrice { get; set; }
    public decimal? CommissionAmount { get; set; }
    public bool? DriverMonthlyPayment { get; set; }

    /// <summary>Straight-line metres from the car to the pickup at assignment.</summary>
    public int? AssignDistanceM { get; set; }

    /// <summary>Pickup zone and stand (ids + titles as they were when archived).</summary>
    public int? ZoneId { get; set; }
    public string? ZoneName { get; set; }
    public int? StandId { get; set; }
    public string? StandName { get; set; }

    public int? DriverId { get; set; }
    public string? DriverName { get; set; }
    public string? DriverNumber { get; set; }
    public int? VehicleId { get; set; }
    public string? VehicleRegistration { get; set; }

    public DateTime? AssignedAt { get; set; }
    public DateTime? ArrivedAt { get; set; }
    public DateTime? PickedUpAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public int? CancelledById { get; set; }
    public string? CancelledByName { get; set; }
    public string? CancelReason { get; set; }
    public string? Note { get; set; }

    /// <summary>Language of the ride-end email to the company (en, sl, de, sr; NULL = Slovenian).</summary>
    public string? MailLanguage { get; set; }

    /// <summary>The ride's app user (mobile_users id in the main database, no FK).</summary>
    public int? MobileUserId { get; set; }

    /// <summary>Names of the special requests (categories).</summary>
    public string[] SpecialRequests { get; set; } = [];

    /// <summary>Addresses of the extra stops on the way, in order.</summary>
    public string[] Stops { get; set; } = [];

    public int CreatedById { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public DateTime ArchivedAt { get; set; }
}
