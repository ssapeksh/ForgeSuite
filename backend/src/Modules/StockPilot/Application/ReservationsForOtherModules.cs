using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Contracts.Inventory;
using ForgeSuite.Modules.StockPilot.Domain;

namespace ForgeSuite.Modules.StockPilot.Application;

/// <summary>
/// StockPilot's side of <see cref="IStockReservations"/> (ADR-008): holding stock for another module's record. Called in
/// process, by a module that has already decided the caller may do this (FlowForge: the final approver), so there is no
/// role check here; the actor is recorded on every reservation and movement as usual.
/// </summary>
public sealed class ReservationsForOtherModules(ICatalogStore catalog, IStockLedger ledger, TimeProvider clock) : IStockReservations
{
    public async Task<ReserveStockResult> ReserveForSourceAsync(StockSource source, IReadOnlyList<StockLineRequest> lines, Guid actorId,
        CancellationToken cancellationToken = default)
    {
        // At most two rounds: the second only when a racing call won the unique index between our read and our write.
        for (var round = 1; ; round++)
        {
            // Idempotent: lines this source already holds (an attempt that crashed before its caller saved) are reused.
            var held = (await ledger.ActiveHoldsForSourceAsync(source.Type, source.Id, cancellationToken)).ToDictionary(h => h.SourceLine);
            var missing = lines.Where(l => !held.ContainsKey(l.LineNumber)).ToList();
            if (missing.Count == 0)
                return Reserved(lines, held);

            var (plans, shortages) = await PlanAsync(source, missing, actorId, cancellationToken);
            if (shortages.Count > 0)
                return new ReserveStockResult([], shortages); // every problem at once, and nothing held

            var outcome = await ledger.ReserveAllAsync(plans.Select(p => p.Plan).ToList(), cancellationToken);
            switch (outcome.Status)
            {
                case ReserveAllStatus.Done:
                    foreach (var (line, plan, _, _) in plans)
                        held[line.LineNumber] = new SourceHold(line.LineNumber, plan.Reservation.Id, line.ProductId, line.WarehouseId, line.Quantity);
                    return Reserved(lines, held);

                case ReserveAllStatus.Short:
                    // Available when we looked, gone by the time we wrote (someone else took it). Nothing was held.
                    var (shortLine, _, sku, code) = plans[outcome.ShortPlanIndex!.Value];
                    return new ReserveStockResult([], [Shortage(shortLine, sku, code, outcome.Available, ShortageReason.Short)]);

                case ReserveAllStatus.AlreadyHeld when round == 1:
                    continue; // a racing call holds these lines now: read them

                default:
                    throw new InvalidOperationException($"Source {source.Type} {source.Id}: its lines kept changing while being reserved.");
            }
        }
    }

    public async Task<int> ReleaseForSourceAsync(StockSource source, Guid actorId, CancellationToken cancellationToken = default)
    {
        var released = 0;
        foreach (var hold in await ledger.ActiveHoldsForSourceAsync(source.Type, source.Id, cancellationToken))
        {
            try
            {
                await ledger.CloseReservationAsync(hold.ReservationId, ReservationStatus.Released, actorId, clock.GetUtcNow(), cancellationToken);
                released++;
            }
            catch (DomainRuleViolationException e) when (e.Code == "reservation.not_active")
            {
                // Ended by someone else in the meantime (an operator, or a racing release): nothing left to do.
            }
        }

        return released;
    }

    private async Task<(List<(StockLineRequest Line, ReservationPlan Plan, string Sku, string WarehouseCode)> Plans, List<StockShortage> Shortages)>
        PlanAsync(StockSource source, IReadOnlyList<StockLineRequest> lines, Guid actorId, CancellationToken cancellationToken)
    {
        var plans = new List<(StockLineRequest, ReservationPlan, string, string)>();
        var shortages = new List<StockShortage>();
        foreach (var line in lines.OrderBy(l => l.LineNumber))
        {
            var product = await catalog.FindProductAsync(line.ProductId, cancellationToken);
            var warehouse = await catalog.FindWarehouseAsync(line.WarehouseId, cancellationToken);
            var available = await ledger.AvailableAsync(line.ProductId, line.WarehouseId, cancellationToken);
            if (product is null || warehouse is null)
            {
                shortages.Add(Shortage(line, product?.Sku, warehouse?.Code, available, ShortageReason.Unavailable));
                continue;
            }

            ReservationPlan plan;
            try
            {
                // The same rules as a reservation made by hand (an active warehouse, the unit's decimals), no expiry
                // (ADR-008 decision 5a), and the source line that makes it idempotent.
                var unit = (await catalog.FindUnitAsync(product.UnitOfMeasureId, cancellationToken))!;
                plan = StockReservation.Plan(product, unit, warehouse, line.Quantity, source.Reference, note: null, expiresAtUtc: null,
                    actorId, clock, new ReservationSource(source.Type, source.Id, line.LineNumber));
            }
            catch (DomainException)
            {
                shortages.Add(Shortage(line, product.Sku, warehouse.Code, available, ShortageReason.Unavailable));
                continue;
            }

            if (available < line.Quantity)
                shortages.Add(Shortage(line, product.Sku, warehouse.Code, available, ShortageReason.Short));
            else
                plans.Add((line, plan, product.Sku, warehouse.Code));
        }

        return (plans, shortages);
    }

    private static ReserveStockResult Reserved(IReadOnlyList<StockLineRequest> lines, IReadOnlyDictionary<int, SourceHold> held) =>
        new(lines.OrderBy(l => l.LineNumber).Select(l => new ReservedLine(l.LineNumber, held[l.LineNumber].ReservationId)).ToList(), []);

    private static StockShortage Shortage(StockLineRequest line, string? sku, string? warehouseCode, decimal available, ShortageReason reason) =>
        new(line.LineNumber, line.ProductId, sku, line.WarehouseId, warehouseCode, line.Quantity, Math.Max(available, 0), reason);
}
