namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Track of the cars from the fleet position feed. Partitioned by day on recorded_at (unit_positions_yyyy_mm_dd,
/// created and dropped by UnitPollingService; kept Units:TrackKeepDays). A row is saved when a car moved,
/// changed status, or at least once a minute.
/// </summary>
public class UnitPosition
{
    public long Id { get; set; }
    public DateTime RecordedAt { get; set; }

    /// <summary>Id of the unit in the feed.</summary>
    public int FeedUnitId { get; set; }

    /// <summary>Car number from the feed (Title).</summary>
    public string UnitTitle { get; set; } = null!;

    /// <summary>vehicles.id matched on vehicle_number = title when saved; no FK (high insert rate).</summary>
    public int? VehicleId { get; set; }

    public decimal Lat { get; set; }
    public decimal Lng { get; set; }
    public short Heading { get; set; }

    /// <summary>Raw feed status (&lt; 0 offline, 0 free, 1 assigning, 2 to customer, 3 with customer).</summary>
    public short Status { get; set; }
}
