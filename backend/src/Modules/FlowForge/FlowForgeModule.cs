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
        services.AddScoped<CurrentRequestViewer>(); // ADR-013: who may see which requests, looked up once per request
        services.AddScoped<CreateRequest>();
        services.AddScoped<UpdateDraft>();
        services.AddScoped<SubmitRequest>();
        services.AddScoped<DecideRequest>();
        services.AddScoped<RequestLineCatalog>(); // ADR-008: request lines checked through StockPilot's catalog contract
        services.AddScoped<RequestNames>(); // P6-1: names and position titles for the screens, through Core's directory

        // Approval flows and the rules that choose them (ADR-010).
        services.AddScoped<IApprovalFlowStore, ApprovalFlowStore>();
        services.AddScoped<CreateApprovalFlow>();
        services.AddScoped<UpdateApprovalFlow>();
        services.AddScoped<DeactivateApprovalFlow>();
        services.AddScoped<ReactivateApprovalFlow>();
        services.AddScoped<CreateApprovalFlowRule>();
        services.AddScoped<UpdateApprovalFlowRule>();
        services.AddScoped<DeactivateApprovalFlowRule>();
        services.AddScoped<ReactivateApprovalFlowRule>();

        // Approval routing (ADR-010): one resolver per step kind.
        services.AddScoped<ApprovalFlowSelector>();
        services.AddScoped<ApprovalRouter>();
        services.AddScoped<IApproverResolver, ReportingLineResolver>();
        services.AddScoped<IApproverResolver, UpToRankResolver>();
        services.AddScoped<IApproverResolver, FixedPositionResolver>();

        return mvc;
    }
}
