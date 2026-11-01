using System.ComponentModel.DataAnnotations;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.Modules.StockPilot.Api.Contracts;

// Validation attributes sit on the record parameters (ISSUE-001). The domain re-checks quantity, unit and text rules.

/// <summary>A receipt or an issue.</summary>
public sealed record StockMovementInputDto(
    Guid ProductId,
    Guid WarehouseId,
    [Range(typeof(decimal), "0.001", "999999999999999.999")] decimal Quantity,
    [StringLength(StockMovement.ReferenceMaxLength)] string? Reference,
    [StringLength(StockMovement.NoteMaxLength)] string? Note);

/// <summary>A correction: which way, how much, and why (decision 2a).</summary>
public sealed record StockAdjustmentInputDto(
    Guid ProductId,
    Guid WarehouseId,
    AdjustmentDirection Direction,
    [Range(typeof(decimal), "0.001", "999999999999999.999")] decimal Quantity,
    [Range(1, int.MaxValue)] int ReasonId,
    [StringLength(StockMovement.ReferenceMaxLength)] string? Reference,
    [StringLength(StockMovement.NoteMaxLength)] string? Note);

public sealed record StockMovementDto(
    long Id, Guid ProductId, string Sku, Guid WarehouseId, string WarehouseCode, MovementType Type, decimal Quantity,
    decimal OnHandAfter, decimal ReservedAfter, decimal AvailableAfter, string? AdjustmentReasonCode,
    string? Reference, string? Note, Guid ActorId, DateTimeOffset OccurredAtUtc);

public sealed record InventoryBalanceDto(
    Guid ProductId, string Sku, string ProductName, string UnitOfMeasureCode, Guid WarehouseId, string WarehouseCode,
    decimal QuantityOnHand, decimal QuantityReserved, decimal QuantityAvailable, DateTimeOffset UpdatedAtUtc);

/// <summary>A product whose total available stock (all warehouses) is at or below its reorder threshold (decision 1a).</summary>
public sealed record LowStockDto(
    Guid ProductId, string Sku, string Name, string UnitOfMeasureCode, decimal ReorderThreshold,
    decimal QuantityOnHand, decimal QuantityAvailable);
