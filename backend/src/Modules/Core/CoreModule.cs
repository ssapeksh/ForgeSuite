using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Infrastructure.Identity;
using ForgeSuite.Modules.Core.Infrastructure.Organization;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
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
        services.AddScoped<CurrentUser>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>()); // one instance per request: one lookup
        services.AddScoped<IOrganizationDirectory, OrganizationDirectory>();

        // ADR-012: the active-user gate. The host puts ActiveUserRequirement on every endpoint; Core, which owns
        // accounts, decides it and writes the 403 user.not_active answer.
        services.AddScoped<IAuthorizationHandler, ActiveUserHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ActiveUserResultHandler>();

        services.AddOptions<OrganizationOptions>().BindConfiguration(OrganizationOptions.SectionName);
        services.AddScoped<IOrganizationStore, OrganizationStore>();
        services.AddScoped<CreateDepartment>();
        services.AddScoped<UpdateDepartment>();
        services.AddScoped<DeactivateDepartment>();
        services.AddScoped<ReactivateDepartment>();
        services.AddScoped<CreatePosition>();
        services.AddScoped<UpdatePosition>();
        services.AddScoped<DeactivatePosition>();
        services.AddScoped<ReactivatePosition>();
        services.AddScoped<AssignPosition>();
        services.AddScoped<EndAssignment>();
        services.AddScoped<MakeAssignmentPrimary>();
        services.AddScoped<PreProvisionUser>();
        services.AddScoped<ChangeUserStatus>();
        services.AddScoped<DemoOrganizationSeeder>();

        return mvc;
    }

    /// <summary>Creates the demo organisation (Development and Demo only; see DemoOrganizationSeeder). Safe to run repeatedly.</summary>
    public static async Task SeedDemoOrganizationAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoOrganizationSeeder>().SeedAsync(cancellationToken);
    }
}
