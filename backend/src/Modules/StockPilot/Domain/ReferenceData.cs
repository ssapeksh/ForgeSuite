namespace ForgeSuite.Modules.StockPilot.Domain;

// Reference data (DB design M5, M6, M9): seeded with fixed ids in the migration, so every environment has the same
// rows and code can refer to them. Read-only through the API for now (P2-1 decision 2a); deactivated, never deleted.

/// <summary>What a product's quantities count. Whole-number units (EA, BOX) reject fractional quantities.</summary>
public sealed class UnitOfMeasure
{
    public const int EachId = 1;

    private UnitOfMeasure()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    internal UnitOfMeasure(int id, string code, string name, bool allowsFractions, bool isActive = true)
    {
        Id = id;
        Code = code;
        Name = name;
        AllowsFractions = allowsFractions;
        IsActive = isActive;
    }

    public int Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }
    public bool AllowsFractions { get; private set; }
    public bool IsActive { get; private set; }

    /// <summary>True when <paramref name="quantity"/> is a valid amount in this unit (whole numbers unless fractions are allowed).</summary>
    public bool Accepts(decimal quantity) => AllowsFractions || decimal.Truncate(quantity) == quantity;

    internal static IReadOnlyList<UnitOfMeasure> Seed { get; } =
    [
        new(EachId, "EA", "Each", allowsFractions: false),
        new(2, "BOX", "Box", allowsFractions: false),
        new(3, "KG", "Kilogram", allowsFractions: true),
        new(4, "L", "Litre", allowsFractions: true),
    ];
}

public sealed class ProductCategory
{
    private ProductCategory()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    internal ProductCategory(int id, string code, string name, bool isActive = true)
    {
        Id = id;
        Code = code;
        Name = name;
        IsActive = isActive;
    }

    public int Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }
    public bool IsActive { get; private set; }

    internal static IReadOnlyList<ProductCategory> Seed { get; } =
    [
        new(1, "ELECTRONICS", "Electronics"),
        new(2, "FURNITURE", "Furniture"),
        new(3, "CONSUMABLES", "Consumables"),
    ];
}

/// <summary>Why stock was corrected by hand (used by adjustments, P2-2).</summary>
public sealed class AdjustmentReason
{
    private AdjustmentReason()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    internal AdjustmentReason(int id, string code, string name, bool isActive = true)
    {
        Id = id;
        Code = code;
        Name = name;
        IsActive = isActive;
    }

    public int Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }
    public bool IsActive { get; private set; }

    internal static IReadOnlyList<AdjustmentReason> Seed { get; } =
    [
        new(1, "DAMAGED", "Damaged"),
        new(2, "LOST", "Lost"),
        new(3, "FOUND", "Found"),
        new(4, "COUNT_CORRECTION", "Count correction"),
    ];
}
