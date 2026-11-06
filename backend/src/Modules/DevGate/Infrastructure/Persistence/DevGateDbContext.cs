using ForgeSuite.Modules.DevGate.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.DevGate.Infrastructure.Persistence;

public sealed class DevGateDbContext(DbContextOptions<DevGateDbContext> options) : DbContext(options)
{
    public const string Schema = DevGateModule.Schema;

    public DbSet<ApiScope> ApiScopes => Set<ApiScope>();
    public DbSet<RateLimitPolicy> RateLimitPolicies => Set<RateLimitPolicy>();
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<ApiClient> ApiClients => Set<ApiClient>();
    public DbSet<ApiClientScope> ApiClientScopes => Set<ApiClientScope>();
    public DbSet<ApiClientSubscription> ApiClientSubscriptions => Set<ApiClientSubscription>();
    public DbSet<ApiCredential> ApiCredentials => Set<ApiCredential>();
    public DbSet<AdminAuditRecord> AdminAuditRecords => Set<AdminAuditRecord>();
    public DbSet<ApiUsageRecord> ApiUsageRecords => Set<ApiUsageRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DevGateDbContext).Assembly);
    }
}
