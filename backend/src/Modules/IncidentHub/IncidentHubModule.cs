using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.IncidentHub;

/// <summary>Registers IncidentHub with the host. Endpoints and persistence arrive in Phase 3.</summary>
public static class IncidentHubModule
{
    public const string Schema = "incidenthub";

    public static IMvcBuilder AddIncidentHubModule(this IMvcBuilder mvc) =>
        mvc.AddApplicationPart(typeof(IncidentHubModule).Assembly);
}
