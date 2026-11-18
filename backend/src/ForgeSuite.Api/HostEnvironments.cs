namespace ForgeSuite.Api;

/// <summary>Environment names beyond the built-in Development and Production (ADR-019).</summary>
public static class HostEnvironments
{
    /// <summary>
    /// The containerised demo stack (deploy/docker/compose.yml): production settings (no OpenAPI pages, a real pepper,
    /// JSON logs), except that the opt-in demo seeders may run.
    /// </summary>
    public const string Demo = "Demo";

    /// <summary>The integration tests' host.</summary>
    public const string Testing = "Testing";

    /// <summary>Whether the opt-in demo seeders (Seed:DemoOrganization, Seed:DemoCatalog) may run here.</summary>
    public static bool AllowsDemoData(this IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment(Demo);
}
