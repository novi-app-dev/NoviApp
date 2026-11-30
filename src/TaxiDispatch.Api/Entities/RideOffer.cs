namespace TaxiDispatch.Api.Entities;

public enum OfferAnswer
{
    /// <summary>The driver accepted in the app, or the dispatcher confirmed / the car picked the passenger up.</summary>
    Accepted,

    /// <summary>The driver pressed Decline in the app.</summary>
    Declined,

    /// <summary>The driver (logged in to a car) did not answer within RideOfferTimeoutSeconds.</summary>
    Timeout,

    /// <summary>The dispatcher took the ride back, gave it to another car or the ride was cancelled.</summary>
    Withdrawn
}

/// <summary>
/// Every time a ride is offered to a driver (status assigning) and how it ended (user's choice). Answer NULL = still
/// waiting; at most one waiting offer per ride. No foreign key to rides: offers stay after the ride is archived
/// (acceptance rate per driver).
/// </summary>
public class RideOffer
{
    public long Id { get; set; }
    public long RideId { get; set; }
    public int DriverId { get; set; }
    public Driver Driver { get; set; } = null!;
    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public DateTime OfferedAt { get; set; }

    /// <summary>Set together with <see cref="Answer"/>.</summary>
    public DateTime? AnsweredAt { get; set; }
    public OfferAnswer? Answer { get; set; }
}
