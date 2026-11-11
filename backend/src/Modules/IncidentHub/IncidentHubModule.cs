using ForgeSuite.BuildingBlocks.BackgroundJobs;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Contracts.Incidents;
using ForgeSuite.Modules.IncidentHub.Application;
using ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.IncidentHub;

/// <summary>
/// Registers IncidentHub (Phase 3, ADR-017) with the host. Owns the incidenthub schema: reference data (categories, SLA
/// policies, escalation levels) and incidents with their SLA deadlines and status history (P3-1a), the lifecycle
/// commands, assignment history and comments (P3-1b), SLA queues and escalation (P3-2).
/// </summary>
public static class IncidentHubModule
{
    public const string Schema = "incidenthub";
    public const string SlaEscalationSection = "IncidentHub:SlaEscalation";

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
        services.AddScoped<PeopleNames>();
        services.AddScoped<ReportIncident>();
        services.AddScoped<IIncidentReporter, IncidentsForOtherModules>(); // ADR-008: problems other modules report
        services.AddScoped<ChangeIncident>();
        services.AddScoped<CommentOnIncident>();

        // SLA escalation (P3-2, ADR-017 §7): a job on the ADR-016 host; the unique index on escalation records makes
        // repeated or parallel runs harmless. Switch off with IncidentHub:SlaEscalation:Enabled = false.
        services.AddScoped<IEscalationStore, EscalationStore>();
        services.AddScoped<EscalationTargets>();
        services.AddScoped<EscalateIncident>();
        services.AddPeriodicJob<EscalateIncidents>(SlaEscalationSection, o => (o.Interval, o.BatchSize) = (TimeSpan.FromMinutes(1), 100));
        return mvc;
    }
}
