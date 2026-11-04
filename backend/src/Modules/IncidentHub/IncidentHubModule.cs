using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.IncidentHub.Application;
using ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.IncidentHub;

/// <summary>
/// Registers IncidentHub (Phase 3, ADR-017) with the host. Owns the incidenthub schema: reference data (categories, SLA
/// policies, escalation levels) and incidents with their SLA deadlines and status history (P3-1a), the lifecycle
/// commands, assignment history and comments (P3-1b).
/// </summary>
public static class IncidentHubModule
{
    public const string Schema = "incidenthub";

    public static IMvcBuilder AddIncidentHubModule(this IMvcBuilder mvc)
    {
        mvc.AddApplicationPart(typeof(IncidentHubModule).Assembly);

        var services = mvc.Services;
        services.AddModuleDbContext<IncidentHubDbContext>(Schema);
        services.AddHealthChecks()
            .AddDbContextCheck<IncidentHubDbContext>("incidenthub-db", tags: ["ready"]);
        services.AddOptions<IncidentHubOptions>().BindConfiguration(IncidentHubOptions.Section);

        services.AddScoped<IIncidentStore, IncidentStore>();
        services.AddScoped<CurrentIncidentViewer>();
        services.AddScoped<SupportTeam>();
        services.AddScoped<ReportIncident>();
        services.AddScoped<ChangeIncident>();
        services.AddScoped<CommentOnIncident>();
        return mvc;
    }
}
