namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Point of interest / saved place ("URGENCA VHOD", "KLUB 300, REGENTOVA CESTA 35", plain addresses) with its exact spot.
/// Offered first in the order form's address suggestions. Imported from the old system's custom locations (poi.xlsx).
/// </summary>
public class Poi
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;
    public double Lat { get; set; }
    public double Lng { get; set; }

    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? UpdatedById { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
