namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Ride status names and colours shown on the screens (table ride_statuses, the old system's list; user's columns:
/// id, name, colour). A ride's <see cref="RideStatus"/> maps to a row by <see cref="IdFor"/>:
/// Ordered 0, Assigning 1, Assigned 2, PickedUp 3, Completed 4, NoShow 5, Cancelled 6 (a driver was assigned) / 7 (never got one).
/// Assigning 1 (car offered, not confirmed yet), Deleted 8 (finished ride removed by a supervisor).
/// </summary>
public class RideStatusInfo
{
    public short Id { get; set; }
    public string Name { get; set; } = null!;

    /// <summary>Hex RGB without '#', upper case, e.g. "D8BFD8".</summary>
    public string Color { get; set; } = null!;

    public static short IdFor(RideStatus status, bool hadDriver) => status switch
    {
        RideStatus.Ordered => 0,
        RideStatus.Assigning => 1,
        RideStatus.Assigned => 2,
        RideStatus.PickedUp => 3,
        RideStatus.Completed => 4,
        RideStatus.NoShow => 5,
        RideStatus.Cancelled => hadDriver ? (short)6 : (short)7,
        RideStatus.Deleted => 8,
        _ => 0,
    };
}
