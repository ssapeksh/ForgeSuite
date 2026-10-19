using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.Core.Infrastructure.Identity;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.Core;

/// <summary>Registers user profiles (core schema) and the ICurrentUser implementation (ADR-001).</summary>
public static class CoreModule
{
    public static IMvcBuilder AddCoreModule(this IMvcBuilder mvc)
    {
        mvc.AddApplicationPart(typeof(CoreModule).Assembly);

        mvc.Services.AddModuleDbContext<CoreDbContext>(CoreDbContext.Schema);
        mvc.Services.AddHealthChecks()
            .AddDbContextCheck<CoreDbContext>("core-db", tags: ["ready"]);

        mvc.Services.AddHttpContextAccessor();
        mvc.Services.AddScoped<ICurrentUser, CurrentUser>();

        return mvc;
    }
}
