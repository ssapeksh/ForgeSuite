using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.StockPilot;

/// <summary>Registers StockPilot with the host. Endpoints and persistence arrive in Phase 2.</summary>
public static class StockPilotModule
{
    public const string Schema = "stockpilot";

    public static IMvcBuilder AddStockPilotModule(this IMvcBuilder mvc) =>
        mvc.AddApplicationPart(typeof(StockPilotModule).Assembly);
}
