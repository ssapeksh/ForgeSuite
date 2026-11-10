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
    string? Reference, string? Note, Guid ActorId, DateTimeOffset OccurredAtUtc, Guid? TransferId, Guid? ReservationId);

/// <summary>Hold stock (P2-5). Leave <c>expiresAtUtc</c> out to hold until released or consumed (decision 1a).</summary>
public sealed record StockReservationInputDto(
    Guid ProductId,
    Guid WarehouseId,
    [Range(typeof(decimal), "0.001", "999999999999999.999")] decimal Quantity,
    [StringLength(StockMovement.ReferenceMaxLength)] string? Reference,
    [StringLength(StockMovement.NoteMaxLength)] string? Note,
    DateTimeOffset? ExpiresAtUtc);

/// <summary>A reservation and its ledger lines: the Reserve, then the Release, Consume or Expire that ended it.</summary>
/// <summary>
/// A reservation with its ledger lines. <c>sourceType</c>, <c>sourceId</c> and <c>sourceLine</c> name the other module's
/// record it holds stock for (ADR-008: "flowforge.request", the request id, its line number); null when made by hand.
/// </summary>
public sealed record StockReservationDto(
    Guid Id, Guid ProductId, string Sku, Guid WarehouseId, string WarehouseCode, decimal Quantity, ReservationStatus Status,
    string? Reference, string? Note, DateTimeOffset? ExpiresAtUtc, Guid ActorId, DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ClosedAtUtc, Guid? ClosedById, string? SourceType, Guid? SourceId, int? SourceLine,
    IReadOnlyList<StockMovementDto> Movements);

/// <summary>Move stock from one warehouse to another (P2-4).</summary>
public sealed record StockTransferInputDto(
    Guid ProductId,
    Guid FromWarehouseId,
    Guid ToWarehouseId,
    [Range(typeof(decimal), "0.001", "999999999999999.999")] decimal Quantity,
    [StringLength(StockMovement.ReferenceMaxLength)] string? Reference,
    [StringLength(StockMovement.NoteMaxLength)] string? Note);

/// <summary>A transfer with its two ledger lines: what left the source and what arrived at the destination.</summary>
public sealed record StockTransferDto(
    Guid Id, Guid ProductId, string Sku, Guid FromWarehouseId, string FromWarehouseCode, Guid ToWarehouseId, string ToWarehouseCode,
    decimal Quantity, string? Reference, string? Note, Guid ActorId, DateTimeOffset OccurredAtUtc,
    StockMovementDto Out, StockMovementDto In);

public sealed record InventoryBalanceDto(
    Guid ProductId, string Sku, string ProductName, string UnitOfMeasureCode, Guid WarehouseId, string WarehouseCode,
    decimal QuantityOnHand, decimal QuantityReserved, decimal QuantityAvailable, DateTimeOffset UpdatedAtUtc);

/// <summary>
/// External API v1 (ADR-018, decision 9a): a partner's view of one product in one warehouse. Business keys, not internal
/// ids; only what can be promised (available), not how it splits into on hand and reserved. Its own type, so the web
/// app's <see cref="InventoryBalanceDto"/> can change without breaking partners.
/// </summary>
public sealed record ExternalStockBalanceDto(
    string Sku, string ProductName, string UnitOfMeasureCode, string WarehouseCode, decimal QuantityAvailable, DateTimeOffset UpdatedAtUtc);

/// <summary>A product whose total available stock (all warehouses) is at or below its reorder threshold (decision 1a).</summary>
public sealed record LowStockDto(
    Guid ProductId, string Sku, string Name, string UnitOfMeasureCode, decimal ReorderThreshold,
    decimal QuantityOnHand, decimal QuantityAvailable);
