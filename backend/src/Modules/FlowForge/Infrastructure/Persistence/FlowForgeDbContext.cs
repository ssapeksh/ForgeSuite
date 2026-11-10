using ForgeSuite.Modules.FlowForge.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;

public sealed class FlowForgeDbContext(DbContextOptions<FlowForgeDbContext> options) : DbContext(options)
{
    public const string Schema = "flowforge";

    public DbSet<BusinessRequest> BusinessRequests => Set<BusinessRequest>();
    public DbSet<RequestApprovalStep> RequestApprovalSteps => Set<RequestApprovalStep>();
    public DbSet<RequestHistoryEntry> RequestHistory => Set<RequestHistoryEntry>();
    public DbSet<RequestLine> RequestLines => Set<RequestLine>();
    public DbSet<RequestType> RequestTypes => Set<RequestType>();
    public DbSet<ApprovalFlow> ApprovalFlows => Set<ApprovalFlow>();
    public DbSet<ApprovalFlowStep> ApprovalFlowSteps => Set<ApprovalFlowStep>();
    public DbSet<ApprovalFlowRule> ApprovalFlowRules => Set<ApprovalFlowRule>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FlowForgeDbContext).Assembly);
    }
}
