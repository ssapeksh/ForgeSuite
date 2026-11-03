using System.Diagnostics.CodeAnalysis;
using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.StockPilot.Domain;

/// <summary>A stock location (DB design M8). The code is fixed at creation, like a product's SKU.</summary>
public sealed class Warehouse : IAuditable
{
    public const int CodeMaxLength = 16;
    public const int NameMaxLength = 200;
    public const int LocationMaxLength = 200;

    private Warehouse()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    public Warehouse(string code, string name, string? location, TimeProvider clock)
    {
        Id = Guid.NewGuid();
        Code = CatalogCode.Normalize(code, CodeMaxLength, "warehouse.code_invalid", "warehouse code");
        IsActive = true;
        CreatedAtUtc = clock.GetUtcNow();
        Update(name, location, clock);
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }
    public string? Location { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    /// <summary>Who created it and who changed it last: filled when it's saved (IAuditable, Gate 2).</summary>
    public Guid CreatedBy { get; private set; }
    public Guid UpdatedBy { get; private set; }

    [MemberNotNull(nameof(Name))]
    public void Update(string name, string? location, TimeProvider clock)
    {
        Name = Product.RequiredText(name, NameMaxLength, "warehouse.name_invalid", "name");
        Location = string.IsNullOrWhiteSpace(location) ? null : location.Trim();
        if (Location?.Length > LocationMaxLength)
            throw new DomainValidationException("warehouse.location_invalid",
                $"Keep the location to {LocationMaxLength} characters.");
        UpdatedAtUtc = clock.GetUtcNow();
    }

    /// <summary>Already inactive: nothing changes. Not while it still holds stock (move or adjust it out first).</summary>
    public void Deactivate(bool holdsStock, TimeProvider clock)
    {
        if (!IsActive)
            return;
        if (holdsStock)
            throw new DomainRuleViolationException("warehouse.has_stock",
                $"Warehouse '{Code}' still holds stock. Move or adjust it out before deactivating the warehouse.");
        IsActive = false;
        UpdatedAtUtc = clock.GetUtcNow();
    }

    public void Reactivate(TimeProvider clock)
    {
        if (IsActive)
            return;
        IsActive = true;
        UpdatedAtUtc = clock.GetUtcNow();
    }
}
