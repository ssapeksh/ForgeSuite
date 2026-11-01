using ForgeSuite.Modules.StockPilot.Api.Contracts;
using ForgeSuite.Modules.StockPilot.Domain;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;

namespace ForgeSuite.Modules.StockPilot.Api;

/// <summary>Read-side projections shared by the inventory and transfer endpoints (CQRS-lite: DTOs straight from SQL).</summary>
internal static class InventoryQueries
{
    public static IQueryable<StockMovementDto> ProjectMovements(this StockPilotDbContext db, IQueryable<StockMovement> movements) =>
        from m in movements
        join p in db.Products on m.ProductId equals p.Id
        join w in db.Warehouses on m.WarehouseId equals w.Id
        select new StockMovementDto(m.Id, p.Id, p.Sku, w.Id, w.Code, m.Type, m.Quantity, m.OnHandAfter, m.ReservedAfter,
            m.OnHandAfter - m.ReservedAfter,
            db.AdjustmentReasons.Where(r => r.Id == m.AdjustmentReasonId).Select(r => r.Code).SingleOrDefault(),
            m.Reference, m.Note, m.ActorId, m.OccurredAtUtc, m.TransferId, m.ReservationId);
}
