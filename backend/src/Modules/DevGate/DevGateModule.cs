using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.DevGate;

/// <summary>Registers DevGate with the host. Endpoints and persistence arrive in Phase 4.</summary>
public static class DevGateModule
{
    public const string Schema = "devgate";

    public static IMvcBuilder AddDevGateModule(this IMvcBuilder mvc) =>
        mvc.AddApplicationPart(typeof(DevGateModule).Assembly);
}
