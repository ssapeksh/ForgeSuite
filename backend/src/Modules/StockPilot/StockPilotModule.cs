using ForgeSuite.BuildingBlocks.BackgroundJobs;
using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Contracts.Inventory;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Infrastructure.Catalog;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.StockPilot;

/// <summary>
/// Registers StockPilot (inventory) with the host. Owns the stockpilot schema: the catalog (products, warehouses,
/// reference data, P2-1), the stock ledger (balances and movements, P2-2), transfers (P2-4) and reservations (P2-5),
/// plus the reservation expiry and idempotency purge jobs (P2-5b).
/// </summary>
public static class StockPilotModule
{
    public const string Schema = "stockpilot";
    public const string ReservationExpirySection = "StockPilot:ReservationExpiry";
    public const string IdempotencyPurgeSection = "StockPilot:IdempotencyPurge";

    public static IMvcBuilder AddStockPilotModule(this IMvcBuilder mvc)
    {
        mvc.AddApplicationPart(typeof(StockPilotModule).Assembly);

        var services = mvc.Services;
        services.AddModuleDbContext<StockPilotDbContext>(Schema);
        services.AddHealthChecks()
            .AddDbContextCheck<StockPilotDbContext>("stockpilot-db", tags: ["ready"]);

        services.AddScoped<ICatalogStore, CatalogStore>();
        services.AddScoped<CreateProduct>();
        services.AddScoped<UpdateProduct>();
        services.AddScoped<ChangeProductActive>();
        services.AddScoped<CreateWarehouse>();
        services.AddScoped<UpdateWarehouse>();
        services.AddScoped<ChangeWarehouseActive>();
        // The stock ledger (ADR-015): guarded single-statement updates plus an append-only movement log.
        services.AddScoped<IStockLedger, StockLedger>();
        services.AddScoped<RecordStockMovement>();
        services.AddScoped<TransferStock>();
        services.AddScoped<ManageReservations>();
        services.AddScoped<DemoCatalogSeeder>();
        // What other modules may read of the catalog (ADR-008): FlowForge checks request lines through it.
        services.AddScoped<IInventoryCatalog, InventoryCatalog>();
        services.AddScoped<IStockReservations, ReservationsForOtherModules>(); // ADR-008: approved stock requests hold stock

        // Background jobs inside the API process (ADR-016). Both write: they expire due reservations and delete
        // idempotency keys past their retention. Switch either off with <section>:Enabled = false.
        services.AddPeriodicJob<ExpireReservations>(ReservationExpirySection, o => (o.Interval, o.BatchSize) = (TimeSpan.FromMinutes(1), 100));
        services.AddPeriodicJob<PurgeIdempotencyRecords<StockPilotDbContext>>(IdempotencyPurgeSection,
            o => (o.Interval, o.BatchSize) = (TimeSpan.FromMinutes(15), 1000));

        return mvc;
    }

    /// <summary>Creates the demo catalog (Development and Demo only; see DemoCatalogSeeder). Safe to run repeatedly.</summary>
    public static async Task SeedDemoCatalogAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoCatalogSeeder>().SeedAsync(cancellationToken);
    }
}
