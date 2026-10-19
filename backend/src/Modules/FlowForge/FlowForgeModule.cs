using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.FlowForge;

/// <summary>Registers FlowForge controllers, persistence and health checks with the host.</summary>
public static class FlowForgeModule
{
    public static IMvcBuilder AddFlowForgeModule(this IMvcBuilder mvc)
    {
        mvc.AddApplicationPart(typeof(FlowForgeModule).Assembly);

        mvc.Services.AddModuleDbContext<FlowForgeDbContext>(FlowForgeDbContext.Schema);
        mvc.Services.AddHealthChecks()
            .AddDbContextCheck<FlowForgeDbContext>("flowforge-db", tags: ["ready"]);

        return mvc;
    }
}
