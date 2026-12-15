namespace TaxiDispatch.Api.Entities;

/// <summary>
/// ordered → assigning (car offered, waiting for the driver to confirm) → assigned → picked_up → completed;
/// cancelled / no_show end a ride early; deleted = a finished ride a supervisor removed (row kept, hidden everywhere).
/// </summary>
public enum RideStatus
{
    Ordered,
    Assigning,
    Assigned,
    PickedUp,
    Completed,
    Cancelled,
    NoShow,
    Deleted
}

public enum RideSource
{
    Phone,
    App,
    Web,

    /// <summary>The driver picked the passenger up on the street (started from the driver app).</summary>
    Street,

    /// <summary>Ordered through a chat bot (Services/Bots).</summary>
    Telegram,
    Whatsapp,
    Viber,
    Signal,
}

/// <summary>
/// A taxi order. Finished rides older than RideArchive:AfterDays are moved to the taxi_history database
/// (see RideArchiveService), so this table only holds recent and open rides.
/// </summary>
public class Ride
{
    public static readonly RideStatus[] OpenStatuses = [RideStatus.Ordered, RideStatus.Assigning, RideStatus.Assigned, RideStatus.PickedUp];
    public static readonly RideStatus[] FinishedStatuses = [RideStatus.Completed, RideStatus.Cancelled, RideStatus.NoShow, RideStatus.Deleted];

    /// <summary>A car has been offered or sent: assigning or assigned (the dispatcher may still change or take it back).</summary>
    public static readonly RideStatus[] CarStatuses = [RideStatus.Assigning, RideStatus.Assigned];

    public long Id { get; set; }
    public RideStatus Status { get; set; } = RideStatus.Ordered;
    public RideSource Source { get; set; } = RideSource.Phone;

    /// <summary>The call the order came in on. Cleared when the call is deleted after a month.</summary>
    public long? CallId { get; set; }
    public Call? Call { get; set; }

    /// <summary>When the dispatcher took the call the ride was ordered on: copied from the call at ordering, because calls
    /// are deleted after a month. NULL = not ordered from an answered call.</summary>
    public DateTime? CallAnsweredAt { get; set; }

    public int? PhoneNumberId { get; set; }
    public PhoneNumber? PhoneNumber { get; set; }

    public int? ClientId { get; set; }
    public Client? Client { get; set; }

    public int? CompanyId { get; set; }
    public Company? Company { get; set; }

    /// <summary>The app customer the ride is for (set by the app, or found from the ride's phone); gets the ride-end email.</summary>
    public int? MobileUserId { get; set; }
    public MobileUser? MobileUser { get; set; }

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

    // ---- payment breakdown, saved on completion (Services/RidePayment.cs); NULL unless completed with a price ----

    /// <summary>Price before the discount (= final price when there is no discount).</summary>
    public decimal? FullPrice { get; set; }

    /// <summary>Full price − final price.</summary>
    public decimal? DiscountAmount { get; set; }

    /// <summary>VAT rate included in the final price (taxable company's rate, else the invoice settings rate).</summary>
    public decimal? VatPercent { get; set; }
    public decimal? VatAmount { get; set; }

    /// <summary>Final price without VAT.</summary>
    public decimal? NetPrice { get; set; }

    /// <summary>Company's share in €: final price × commission %.</summary>
    public decimal? CommissionAmount { get; set; }

    /// <summary>The driver was on a fixed monthly payment when the ride ended (commission 0).</summary>
    public bool? DriverMonthlyPayment { get; set; }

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
    /// <summary>The driver tapped Arrived in the app (at the pickup, waiting); cleared when the ride is (re)assigned.</summary>
    public DateTime? ArrivedAt { get; set; }

    public DateTime? PickedUpAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public DateTime? CancelledAt { get; set; }
    public int? CancelledById { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>For the driver: "wheelchair", "call on arrival"...</summary>
    public string? Note { get; set; }

    /// <summary>Language of the ride-end email to the company: en, sl, de or sr; NULL = Slovenian.</summary>
    public string? MailLanguage { get; set; }

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }

    /// <summary>PostgreSQL xmin: two dispatchers changing the same ride at once → the second gets 409.</summary>
    public uint Version { get; set; }

    public List<RideCategory> Categories { get; set; } = [];

    /// <summary>Extra stops between pickup and destination, in driving order.</summary>
    public List<RideStop> Stops { get; set; } = [];
}

/// <summary>An extra stop on the way: the route goes pickup → stop 1 → stop 2 … → destination.</summary>
public class RideStop
{
    /// <summary>Most stops a ride may have (user's choice: keeps the order form from scrolling).</summary>
    public const int Max = 3;

    public long RideId { get; set; }
    public Ride Ride { get; set; } = null!;

    /// <summary>1 = first stop after the pickup.</summary>
    public short Position { get; set; }

    public string Address { get; set; } = null!;
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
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
