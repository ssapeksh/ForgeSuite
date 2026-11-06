using ForgeSuite.BuildingBlocks.BackgroundJobs;
using ForgeSuite.BuildingBlocks.Identity;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.DevGate.Api;
using ForgeSuite.Modules.DevGate.Application;
using ForgeSuite.Modules.DevGate.Domain;
using ForgeSuite.Modules.DevGate.Infrastructure.Authentication;
using ForgeSuite.Modules.DevGate.Infrastructure.Persistence;
using ForgeSuite.Modules.DevGate.Infrastructure.RateLimiting;
using ForgeSuite.Modules.DevGate.Infrastructure.Usage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.DevGate;

/// <summary>
/// Registers DevGate (Phase 4, ADR-006) with the host. Owns the devgate schema: scopes, rate-limit policies and plans
/// (seeded), API clients, their keys and the admin audit trail (P4-1); authenticates and rate-limits the external API
/// (P4-2, ADR-018) and records its usage (P4-3). The host must call UseExternalApiUsage before UseAuthentication,
/// UseRateLimiter after UseAuthorization, and map controllers with ApplyAccessGates.
/// </summary>
public static class DevGateModule
{
    public const string Schema = "devgate";
    public const string UsagePurgeSection = "DevGate:UsagePurge";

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

        // P4-2 (ADR-018): the API-key scheme beside JWT bearer (not the default: only external endpoints' policy names
        // it), the scope check, and the per-client rate limits external endpoints are mapped with.
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ExternalApi.Scheme, displayName: "API key", configureOptions: null);
        services.AddSingleton<IAuthorizationHandler, ScopeHandler>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy<ClientLimitKey, ClientRateLimitPolicy>(ExternalApi.RateLimitPolicy);
        });

        // P4-3: usage of the external API, buffered in memory and written in batches; purged after the retention period.
        services.AddOptions<UsageWriterOptions>().BindConfiguration(UsageWriterOptions.Section);
        services.AddScoped<UsageQueries>();
        services.AddSingleton<UsageRecorder>();
        services.AddSingleton<IUsageRecorder>(sp => sp.GetRequiredService<UsageRecorder>());
        services.AddHostedService<UsageWriterService>();
        services.AddPeriodicJob<PurgeUsageRecords>(UsagePurgeSection, o => (o.Interval, o.BatchSize) = (TimeSpan.FromHours(1), 5000));
        return mvc;
    }

    /// <summary>
    /// Records external API usage (P4-3). Goes before UseAuthentication: it wraps authentication, authorization and the
    /// rate limiter, so it also sees 403 and 429 answers; it records only calls with an accepted key.
    /// </summary>
    public static IApplicationBuilder UseExternalApiUsage(this IApplicationBuilder app) => app.UseMiddleware<UsageRecordingMiddleware>();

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
