using System.ComponentModel.DataAnnotations;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.Modules.StockPilot.Api.Contracts;

// Validation attributes sit on the record parameters, not [property: …] targets (see ISSUE-001). The domain checks the
// same rules again (and normalises codes), so a caller that bypasses the attributes still can't store bad data.

public sealed record CreateProductDto(
    [Required, StringLength(Product.SkuMaxLength, MinimumLength = 2)] string Sku,
    [Required, StringLength(Product.NameMaxLength, MinimumLength = 2)] string Name,
    [StringLength(Product.DescriptionMaxLength)] string? Description,
    [Range(1, int.MaxValue)] int CategoryId,
    [Range(1, int.MaxValue)] int UnitOfMeasureId,
    [Range(typeof(decimal), "0", "999999999999999.999")] decimal ReorderThreshold);

/// <summary>SKU and unit of measure can't change after creation (P2-1 decision 1a).</summary>
public sealed record UpdateProductDto(
    [Required, StringLength(Product.NameMaxLength, MinimumLength = 2)] string Name,
    [StringLength(Product.DescriptionMaxLength)] string? Description,
    [Range(1, int.MaxValue)] int CategoryId,
    [Range(typeof(decimal), "0", "999999999999999.999")] decimal ReorderThreshold);

public sealed record ProductDto(
    Guid Id, string Sku, string Name, string? Description,
    int CategoryId, string CategoryName, int UnitOfMeasureId, string UnitOfMeasureCode,
    decimal ReorderThreshold, bool IsActive, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    Guid CreatedBy, Guid UpdatedBy, string ETag);

public sealed record CreateWarehouseDto(
    [Required, StringLength(Warehouse.CodeMaxLength, MinimumLength = 2)] string Code,
    [Required, StringLength(Warehouse.NameMaxLength, MinimumLength = 2)] string Name,
    [StringLength(Warehouse.LocationMaxLength)] string? Location);

public sealed record UpdateWarehouseDto(
    [Required, StringLength(Warehouse.NameMaxLength, MinimumLength = 2)] string Name,
    [StringLength(Warehouse.LocationMaxLength)] string? Location);

public sealed record WarehouseDto(
    Guid Id, string Code, string Name, string? Location, bool IsActive,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, Guid CreatedBy, Guid UpdatedBy, string ETag);

public sealed record UnitOfMeasureDto(int Id, string Code, string Name, bool AllowsFractions, bool IsActive);

/// <summary>Product categories and adjustment reasons share this shape.</summary>
public sealed record ReferenceItemDto(int Id, string Code, string Name, bool IsActive);
