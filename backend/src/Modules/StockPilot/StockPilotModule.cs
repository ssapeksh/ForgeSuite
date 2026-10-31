using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.StockPilot.Application;
using ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.StockPilot;

/// <summary>
/// Registers StockPilot (inventory) with the host. Owns the stockpilot schema. P2-1: the catalog (products,
/// warehouses, reference data); stock balances and movements arrive in P2-2.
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
