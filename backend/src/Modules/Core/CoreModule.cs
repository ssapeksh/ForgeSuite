using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Infrastructure.Identity;
using ForgeSuite.Modules.Core.Infrastructure.Organization;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.Core;

/// <summary>
/// Registers user profiles and ICurrentUser (ADR-001), and the organisation structure with its
/// IOrganizationDirectory contract (ADR-009). Owns the core schema.
/// </summary>
public static class CoreModule
{
    public static IMvcBuilder AddCoreModule(this IMvcBuilder mvc)
    {
        mvc.AddApplicationPart(typeof(CoreModule).Assembly);

        var services = mvc.Services;
        services.AddModuleDbContext<CoreDbContext>(CoreDbContext.Schema);
        services.AddHealthChecks()
            .AddDbContextCheck<CoreDbContext>("core-db", tags: ["ready"]);

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<IOrganizationDirectory, OrganizationDirectory>();

        services.AddScoped<IOrganizationStore, OrganizationStore>();
        services.AddScoped<CreateDepartment>();
        services.AddScoped<UpdateDepartment>();
        services.AddScoped<DeactivateDepartment>();
        services.AddScoped<CreatePosition>();
        services.AddScoped<UpdatePosition>();
        services.AddScoped<DeactivatePosition>();
        services.AddScoped<AssignPosition>();
        services.AddScoped<EndAssignment>();
        services.AddScoped<MakeAssignmentPrimary>();
        services.AddScoped<PreProvisionUser>();
        services.AddScoped<DemoOrganizationSeeder>();

        return mvc;
    }

    /// <summary>Creates the demo organisation (Development only; see DemoOrganizationSeeder). Safe to run repeatedly.</summary>
    public static async Task SeedDemoOrganizationAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoOrganizationSeeder>().SeedAsync(cancellationToken);
    }
}
