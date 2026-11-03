using System.Diagnostics.CodeAnalysis;
using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.StockPilot.Domain;

/// <summary>
/// The item master (DB design M7). SKU and unit of measure are fixed at creation (P2-1 decision 1a): stock movements
/// and outside systems refer to the SKU, and changing the unit under existing stock would silently change what a
/// quantity means. A wrong one is fixed by deactivating the product and creating another.
/// </summary>
public sealed class Product : IAuditable
{
    public const int SkuMaxLength = 32;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;

    /// <summary>Quantities are decimal(18,3): up to 15 digits before the point, 3 after (grams in KG, millilitres in L).</summary>
    public const int QuantityPrecision = 18;
    public const int QuantityScale = 3;

    private Product()
    {
        Sku = string.Empty;
        Name = string.Empty;
    }

    public Product(string sku, string name, string? description, ProductCategory category, UnitOfMeasure unit,
        decimal reorderThreshold, TimeProvider clock)
    {
        if (!unit.IsActive)
            throw new DomainRuleViolationException("product.unit_inactive", $"Unit '{unit.Code}' is no longer in use.");

        Id = Guid.NewGuid();
        Sku = CatalogCode.Normalize(sku, SkuMaxLength, "product.sku_invalid", "SKU");
        UnitOfMeasureId = unit.Id;
        IsActive = true;
        CreatedAtUtc = clock.GetUtcNow();
        Set(name, description, category, unit, reorderThreshold, clock);
    }

    public Guid Id { get; private set; }
    public string Sku { get; private set; }
    public string Name { get; private set; }
    public string? Description { get; private set; }
    public int CategoryId { get; private set; }
    public int UnitOfMeasureId { get; private set; }

    /// <summary>At or below this much available stock, the product shows in the low-stock report (P2-2).</summary>
    public decimal ReorderThreshold { get; private set; }

    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    /// <summary>Who created it and who changed it last: filled when it's saved (IAuditable, Gate 2).</summary>
    public Guid CreatedBy { get; private set; }
    public Guid UpdatedBy { get; private set; }

    /// <summary>Everything editable. <paramref name="unit"/> is the product's own unit, needed to check the threshold.</summary>
    public void Update(string name, string? description, ProductCategory category, UnitOfMeasure unit,
        decimal reorderThreshold, TimeProvider clock)
    {
        if (unit.Id != UnitOfMeasureId)
            throw new ArgumentException("Pass the product's own unit of measure.", nameof(unit));
        Set(name, description, category, unit, reorderThreshold, clock);
    }

    /// <summary>Hidden from new use; history keeps pointing at it. Already inactive: nothing changes.</summary>
    public void Deactivate(TimeProvider clock)
    {
        if (!IsActive)
            return;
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

    [MemberNotNull(nameof(Name))]
    private void Set(string name, string? description, ProductCategory category, UnitOfMeasure unit,
        decimal reorderThreshold, TimeProvider clock)
    {
        // A retired category can't be chosen, but a product already in it can still be edited.
        if (!category.IsActive && category.Id != CategoryId)
            throw new DomainRuleViolationException("product.category_inactive", $"Category '{category.Code}' is no longer in use.");
        if (reorderThreshold < 0 || decimal.Round(reorderThreshold, QuantityScale) != reorderThreshold)
            throw new DomainValidationException("product.threshold_invalid",
                $"The reorder threshold must be zero or more, with at most {QuantityScale} decimal places.");
        if (!unit.Accepts(reorderThreshold))
            throw new DomainValidationException("product.threshold_invalid",
                $"Products counted in {unit.Code} use whole numbers, so the reorder threshold must be a whole number.");

        Name = RequiredText(name, NameMaxLength, "product.name_invalid", "name");
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (Description?.Length > DescriptionMaxLength)
            throw new DomainValidationException("product.description_invalid", $"Keep the description to {DescriptionMaxLength} characters.");
        CategoryId = category.Id;
        ReorderThreshold = reorderThreshold;
        UpdatedAtUtc = clock.GetUtcNow();
    }

    internal static string RequiredText(string? value, int maxLength, string errorCode, string what)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Length < 2 || text.Length > maxLength)
            throw new DomainValidationException(errorCode, $"The {what} must be 2–{maxLength} characters.");
        return text;
    }
}
