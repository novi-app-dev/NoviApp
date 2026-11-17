namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Dispatch zone: an area drawn on the map (one polygon). Columns follow the old system's zone table (Metro.xlsx).
/// </summary>
public class Zone
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;

    /// <summary>Metres: how far from the pickup auto dispatch may look for a car (null = no limit).</summary>
    public int? AutodispatchDistanceLimit { get; set; }

    /// <summary>Longest a driver may need to reach the pickup, in minutes (null = no limit).</summary>
    public int? DriverPickupMaximumMinutes { get; set; }

    /// <summary>Zones to look in, in this order, when this one has no free car.</summary>
    public int? BackupZone1Id { get; set; }
    public int? BackupZone2Id { get; set; }
    public int? BackupZone3Id { get; set; }
    public int? BackupZone4Id { get; set; }
    public int? BackupZone5Id { get; set; }

    /// <summary>Sort order in lists.</summary>
    public int OrderValue { get; set; }

    /// <summary>Middle of the polygon (average of its points), set on save.</summary>
    public double? LatCenter { get; set; }
    public double? LonCenter { get; set; }

    /// <summary>Polygon corners as [lat, lon] pairs, not closed (the last point is not repeated). jsonb.</summary>
    public double[][] Polygon { get; set; } = [];

    /// <summary>Null for zones imported from the old system.</summary>
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>
/// Taxi stand. <see cref="LocationPolygon"/> = the stand itself: a car inside it is registered to the stand.
/// <see cref="AddressPolygon"/> = all addresses that belong to the stand (orders from there go to its cars).
/// </summary>
public class Stand
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;

    /// <summary>Stand to use when this one has no car.</summary>
    public int? BackupStandId { get; set; }

    /// <summary>Sort order in lists.</summary>
    public int OrderValue { get; set; }

    /// <summary>[lat, lon] pairs, not closed. jsonb.</summary>
    public double[][] LocationPolygon { get; set; } = [];

    /// <summary>[lat, lon] pairs, not closed. jsonb.</summary>
    public double[][] AddressPolygon { get; set; } = [];

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
