namespace TaxiDispatch.Api.Entities;

/// <summary>ordered → assigned → picked_up → completed; cancelled / no_show end a ride early.</summary>
public enum RideStatus
{
    Ordered,
    Assigned,
    PickedUp,
    Completed,
    Cancelled,
    NoShow
}

public enum RideSource
{
    Phone,
    App,
    Web
}

/// <summary>
/// A taxi order. Finished rides older than RideArchive:AfterDays are moved to the taxi_history database
/// (see RideArchiveService), so this table only holds recent and open rides.
/// </summary>
public class Ride
{
    public static readonly RideStatus[] OpenStatuses = [RideStatus.Ordered, RideStatus.Assigned, RideStatus.PickedUp];
    public static readonly RideStatus[] FinishedStatuses = [RideStatus.Completed, RideStatus.Cancelled, RideStatus.NoShow];

    public long Id { get; set; }
    public RideStatus Status { get; set; } = RideStatus.Ordered;
    public RideSource Source { get; set; } = RideSource.Phone;

    /// <summary>The call the order came in on. Cleared when the call is deleted after a month.</summary>
    public long? CallId { get; set; }
    public Call? Call { get; set; }

    public int? PhoneNumberId { get; set; }
    public PhoneNumber? PhoneNumber { get; set; }

    public int? ClientId { get; set; }
    public Client? Client { get; set; }

    public int? CompanyId { get; set; }
    public Company? Company { get; set; }

    public string? PassengerName { get; set; }

    /// <summary>E.164.</summary>
    public string? PassengerPhone { get; set; }

    public short Passengers { get; set; } = 1;

    public string PickupAddress { get; set; } = null!;
    public decimal? PickupLat { get; set; }
    public decimal? PickupLng { get; set; }
    public string? DestinationAddress { get; set; }
    public decimal? DestinationLat { get; set; }
    public decimal? DestinationLng { get; set; }

    /// <summary>NULL = as soon as possible; set = pre-booked.</summary>
    public DateTime? PickupAt { get; set; }

    /// <summary>Pre-booking: minutes before pickup when the ride turns red in the Pre-booked list (time to send it). NULL for ASAP rides.</summary>
    public int? PrebookAlertMinutes { get; set; }

    /// <summary>From OSRM. NULL when there is no destination or routing was unavailable.</summary>
    public decimal? RouteDistanceKm { get; set; }
    public int? RouteDurationMin { get; set; }

    public int TariffId { get; set; }
    public Tariff Tariff { get; set; } = null!;

    public int? PaymentTypeId { get; set; }
    public PaymentType? PaymentType { get; set; }

    /// <summary>Copied from the company when the ride is ordered.</summary>
    public decimal? DiscountPercent { get; set; }
    public bool SignatureRequired { get; set; }

    public decimal? EstimatedPriceMin { get; set; }
    public decimal? EstimatedPriceMax { get; set; }
    public decimal? FinalPrice { get; set; }
    public decimal? FinalDistanceKm { get; set; }
    public int? WaitMinutes { get; set; }

    /// <summary>Company's share of the final price, 0–100: the driver's or the global %, frozen when the ride is completed.</summary>
    public decimal? CommissionPercent { get; set; }

    /// <summary>Straight-line metres from the car's live position to the pickup when the ride was assigned (NULL = no position).</summary>
    public int? AssignDistanceM { get; set; }

    /// <summary>Zone the pickup lies in (set whenever the pickup is located; null = outside every zone / no coordinates).</summary>
    public int? ZoneId { get; set; }
    public Zone? Zone { get; set; }

    /// <summary>Stand whose address area holds the pickup.</summary>
    public int? StandId { get; set; }
    public Stand? Stand { get; set; }

    public int? DriverId { get; set; }
    public Driver? Driver { get; set; }
    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public DateTime? AssignedAt { get; set; }
    public DateTime? PickedUpAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public DateTime? CancelledAt { get; set; }
    public int? CancelledById { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>For the driver: "wheelchair", "call on arrival"...</summary>
    public string? Note { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }

    /// <summary>PostgreSQL xmin: two dispatchers changing the same ride at once → the second gets 409.</summary>
    public uint Version { get; set; }

    public List<RideCategory> Categories { get; set; } = [];
}

/// <summary>Special requests of a ride (driver and vehicle categories), prefilled from the company.</summary>
public class RideCategory
{
    public long RideId { get; set; }
    public Ride Ride { get; set; } = null!;

    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}
