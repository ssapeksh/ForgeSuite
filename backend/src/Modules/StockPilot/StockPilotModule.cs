using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.StockPilot;

/// <summary>
/// Registers StockPilot (inventory) with the host. Owns the stockpilot schema: the catalog (products, warehouses,
/// reference data, P2-1), the stock ledger (balances and movements, P2-2), transfers (P2-4) and reservations (P2-5).
/// </summary>
public static class StockPilotModule
{
    public const string Schema = "stockpilot";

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

        return mvc;
    }

    /// <summary>Creates the demo catalog (Development only; see DemoCatalogSeeder). Safe to run repeatedly.</summary>
    public static async Task SeedDemoCatalogAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoCatalogSeeder>().SeedAsync(cancellationToken);
    }
}
