using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Application;
using ForgeSuite.Modules.FlowForge.Application.Approvals;
using ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.Modules.FlowForge;

/// <summary>Registers FlowForge controllers, use cases, approval routing, persistence and health checks with the host.</summary>
public static class FlowForgeModule
{
    public static IMvcBuilder AddFlowForgeModule(this IMvcBuilder mvc)
    {
        mvc.AddApplicationPart(typeof(FlowForgeModule).Assembly);

        var services = mvc.Services;
        services.AddModuleDbContext<FlowForgeDbContext>(FlowForgeDbContext.Schema);
        services.AddHealthChecks()
            .AddDbContextCheck<FlowForgeDbContext>("flowforge-db", tags: ["ready"]);
        services.AddOptions<FlowForgeOptions>().BindConfiguration(FlowForgeOptions.SectionName);

        services.AddScoped<IBusinessRequestStore, BusinessRequestStore>();
        services.AddScoped<CreateRequest>();
        services.AddScoped<UpdateDraft>();
        services.AddScoped<SubmitRequest>();
        services.AddScoped<DecideRequest>();

        // Approval routing (ADR-010): one resolver per rule kind.
        services.AddScoped<ApprovalRouter>();
        services.AddScoped<IApproverResolver, ReportingLineResolver>();

        return mvc;
    }
}
