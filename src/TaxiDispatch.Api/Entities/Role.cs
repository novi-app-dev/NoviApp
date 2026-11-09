namespace TaxiDispatch.Api.Entities;

public class Role
{
    public int Id { get; set; }

    /// <summary>Stored in column "role" (a property can't share its class name).</summary>
    public string Name { get; set; } = null!;

    public string? Description { get; set; }
}
