using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.DevGate;

/// <summary>
/// Registers DevGate (Phase 4, ADR-006) with the host. Owns the devgate schema: scopes, rate-limit policies and plans
/// (seeded), API clients, their keys and the admin audit trail (P4-1).
/// </summary>
public static class DevGateModule
{
    public const string Schema = "devgate";

    public static IMvcBuilder AddDevGateModule(this IMvcBuilder mvc)
    {
        mvc.AddApplicationPart(typeof(DevGateModule).Assembly);

        var services = mvc.Services;
        services.AddModuleDbContext<DevGateDbContext>(Schema);
        services.AddHealthChecks().AddDbContextCheck<DevGateDbContext>("devgate-db", tags: ["ready"]);
        services.AddHttpContextAccessor();

        // The pepper (ADR-006): required everywhere but Development, where a labelled development-only value is used if
        // none is configured (and the API says so at startup). A missing or short pepper elsewhere stops the app.
        services.AddOptions<DevGateOptions>()
            .BindConfiguration(DevGateOptions.Section)
            .PostConfigure<IHostEnvironment>((options, environment) =>
            {
                if (!options.HasValidPepper && environment.IsDevelopment())
                    options.KeyPepper = DevGateOptions.DevelopmentPepper;
            })
            .Validate(options => options.HasValidPepper,
                $"{DevGateOptions.Section}:KeyPepper must be set to a secret of at least {ApiKeyFormat.MinPepperLength} characters (ADR-006).")
            .ValidateOnStart();
        services.AddHostedService<DevelopmentPepperWarning>();

        services.AddScoped<IDevGateStore, DevGateStore>();
        services.AddScoped<ICorrelationId, HttpCorrelationId>();
        services.AddScoped<AuditTrail>();
        services.AddScoped<ClientAdministration>();
        services.AddScoped<KeyAdministration>();
        return mvc;
    }

    /// <summary>Says at startup when keys are hashed with the development-only pepper (never silently).</summary>
    private sealed class DevelopmentPepperWarning(IOptions<DevGateOptions> options, ILogger<DevelopmentPepperWarning> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (options.Value.KeyPepper == DevGateOptions.DevelopmentPepper)
                logger.LogWarning("DevGate is using the development-only key pepper. Set DevGate:KeyPepper in User Secrets to use your own.");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
