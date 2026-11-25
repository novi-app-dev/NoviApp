namespace TaxiDispatch.Api.Entities;

public enum ShiftEndReason
{
    /// <summary>The driver logged out in the driver app.</summary>
    Logout,

    /// <summary>The app stopped reporting for too long.</summary>
    Timeout,

    /// <summary>Ended by a dispatcher / admin.</summary>
    Admin,

    /// <summary>Another driver logged in to the same car, or the driver logged in to another car (user's choice).</summary>
    Takeover
}

/// <summary>
/// Who drove which car and when (user's choice; filled by the driver app's car login, built later). A shift runs until
/// ended_at is set; a driver and a vehicle each have at most one running shift.
/// </summary>
public class DriverShift
{
    public long Id { get; set; }
    public int DriverId { get; set; }
    public Driver Driver { get; set; } = null!;
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    /// <summary>Phone / app install id that started the shift.</summary>
    public string? DeviceId { get; set; }

    public DateTime StartedAt { get; set; }

    /// <summary>NULL = the shift is running.</summary>
    public DateTime? EndedAt { get; set; }
    public ShiftEndReason? EndReason { get; set; }

    // --- Shift totals (user's list), filled when the shift ends (NULL while it runs), see ShiftService ---

    /// <summary>Rides sent (offered) to the driver during the shift.</summary>
    public int? RidesOffered { get; set; }

    /// <summary>Rides the driver accepted ("Driver confirmed").</summary>
    public int? RidesAccepted { get; set; }

    /// <summary>Completed (successful) rides.</summary>
    public int? RidesCompleted { get; set; }

    /// <summary>Rides the driver started himself on the street (source Street).</summary>
    public int? StreetPickups { get; set; }

    /// <summary>Time on pause (Pause button in the driver app, user's choice); running total, kept at the end.</summary>
    public int PauseSeconds { get; set; }

    /// <summary>When the running pause started (Pause button); NULL = not on pause. Resume adds the time to PauseSeconds.</summary>
    public DateTime? PauseStartedAt { get; set; }

    /// <summary>Sum of the completed rides' prices (= cash + card + invoice + other payment types).</summary>
    public decimal? Earned { get; set; }
    public decimal? Cash { get; set; }
    public decimal? Card { get; set; }

    /// <summary>Completed rides paid by invoice (payment type INV).</summary>
    public decimal? Invoice { get; set; }
}

/// <summary>
/// Current state of one car (one row per vehicle): logged-in driver, last position and status. Replaces the in-memory
/// feed snapshot once the driver app reports; the history stays in unit_positions / driver_shifts.
/// </summary>
public class UnitState
{
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    /// <summary>Running shift of the car; NULL = nobody logged in.</summary>
    public long? ShiftId { get; set; }
    public DriverShift? Shift { get; set; }

    /// <summary>Logged-in driver.</summary>
    public int? DriverId { get; set; }
    public Driver? Driver { get; set; }

    public string? DeviceId { get; set; }
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
    public short? Heading { get; set; }

    /// <summary>Same values as the car feed: &lt; 0 offline, 0 free, 1 assigning, 2 on the way to the customer, 3 with the customer.</summary>
    public short Status { get; set; }

    public long? RideId { get; set; }

    /// <summary>Time of the last GPS fix.</summary>
    public DateTime? PositionAt { get; set; }

    /// <summary>Whether the device has a position (GPS fix) — true / false.</summary>
    public bool Position { get; set; }

    /// <summary>Taximeter state reported by the car.</summary>
    public short? Taximeter { get; set; }

    /// <summary>Time of the car's last task.</summary>
    public DateTime? LastTask { get; set; }

    public DateTime UpdatedAt { get; set; }
}
