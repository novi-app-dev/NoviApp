namespace TaxiDispatch.Api.Entities;

/// <summary>'Driver' or 'Vehicle'.</summary>
public class CategoryType
{
    public const int Driver = 1;
    public const int Vehicle = 2;

    public int Id { get; set; }
    public string Type { get; set; } = null!;
    public string? Description { get; set; }
}

/// <summary>Driver and vehicle categories in one table, told apart by <see cref="TypeId"/>.</summary>
public class Category
{
    public int Id { get; set; }
    public int TypeId { get; set; }
    public CategoryType Type { get; set; } = null!;

    /// <summary>'Speaks German', 'Station wagon', '7 seats'...</summary>
    public string Name { get; set; } = null!;

    public string? Description { get; set; }
}

/// <summary>Which categories a company requires.</summary>
public class CompanyCategory
{
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;

    public int CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
}
