using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.DevGate.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.DevGate.Infrastructure.Persistence;

// Reference data lives in the migration (HasData): every environment needs the same rows with the same ids.

internal sealed class ApiScopeConfiguration : IEntityTypeConfiguration<ApiScope>
{
    public void Configure(EntityTypeBuilder<ApiScope> scope)
    {
        scope.ToTable("ApiScopes");
        scope.Property(x => x.Id).ValueGeneratedNever();
        scope.Property(x => x.Name).HasMaxLength(64);
        scope.Property(x => x.Description).HasMaxLength(200);
        scope.HasIndex(x => x.Name).IsUnique();
        scope.HasData(ApiScope.Seed.Select(s => new { s.Id, s.Name, s.Description, s.IsActive }));
    }
}

internal sealed class RateLimitPolicyConfiguration : IEntityTypeConfiguration<RateLimitPolicy>
{
    public void Configure(EntityTypeBuilder<RateLimitPolicy> policy)
    {
        policy.ToTable("RateLimitPolicies", table =>
            table.HasCheckConstraint("CK_RateLimitPolicies_Limits", "[PermitLimit] > 0 AND [WindowSeconds] > 0"));
        policy.Property(x => x.Id).ValueGeneratedNever();
        policy.Property(x => x.Code).HasMaxLength(32);
        policy.Property(x => x.Algorithm).HasConversion<string>().HasMaxLength(16);
        policy.HasIndex(x => x.Code).IsUnique();
        policy.HasData(RateLimitPolicy.Seed.Select(p => new { p.Id, p.Code, p.Algorithm, p.PermitLimit, p.WindowSeconds, p.IsActive }));
    }
}

internal sealed class SubscriptionPlanConfiguration : IEntityTypeConfiguration<SubscriptionPlan>
{
    public void Configure(EntityTypeBuilder<SubscriptionPlan> plan)
    {
        plan.ToTable("SubscriptionPlans", table =>
            table.HasCheckConstraint("CK_SubscriptionPlans_Quota", "[MonthlyQuota] IS NULL OR [MonthlyQuota] > 0"));
        plan.Property(x => x.Id).ValueGeneratedNever();
        plan.Property(x => x.Code).HasMaxLength(32);
        plan.Property(x => x.Name).HasMaxLength(100);
        plan.HasIndex(x => x.Code).IsUnique();
        plan.HasOne<RateLimitPolicy>().WithMany().HasForeignKey(x => x.RateLimitPolicyId).OnDelete(DeleteBehavior.Restrict);
        plan.HasData(SubscriptionPlan.Seed.Select(p => new { p.Id, p.Code, p.Name, p.RateLimitPolicyId, p.MonthlyQuota, p.IsActive }));
    }
}

internal sealed class ApiClientConfiguration : IEntityTypeConfiguration<ApiClient>
{
    public void Configure(EntityTypeBuilder<ApiClient> client)
    {
        client.ToTable("ApiClients");
        client.HasRowVersion();
        client.Property(x => x.Id).ValueGeneratedNever();
        client.Property(x => x.Name).HasMaxLength(ApiClient.NameMaxLength);
        client.Property(x => x.Description).HasMaxLength(ApiClient.DescriptionMaxLength);
        client.Property(x => x.ContactEmail).HasMaxLength(ApiClient.EmailMaxLength);
        client.HasIndex(x => x.Name).IsUnique(); // case-insensitive with the default collation
        client.Ignore(x => x.ActiveSubscription);

        // A removed scope is a deleted join row (the grant is gone; the audit records it). Clients themselves are
        // never deleted, so the cascade only ever applies to grants removed from the collection.
        client.HasMany(x => x.Scopes).WithOne().HasForeignKey(x => x.ApiClientId).OnDelete(DeleteBehavior.Cascade);
        client.Navigation(x => x.Scopes).HasField("_scopes").UsePropertyAccessMode(PropertyAccessMode.Field);
        client.HasMany(x => x.Subscriptions).WithOne().HasForeignKey(x => x.ApiClientId).OnDelete(DeleteBehavior.Restrict);
        client.Navigation(x => x.Subscriptions).HasField("_subscriptions").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ApiClientScopeConfiguration : IEntityTypeConfiguration<ApiClientScope>
{
    public void Configure(EntityTypeBuilder<ApiClientScope> grant)
    {
        grant.ToTable("ApiClientScopes");
        grant.HasKey(x => new { x.ApiClientId, x.ApiScopeId });
        grant.HasOne<ApiScope>().WithMany().HasForeignKey(x => x.ApiScopeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ApiClientSubscriptionConfiguration : IEntityTypeConfiguration<ApiClientSubscription>
{
    public void Configure(EntityTypeBuilder<ApiClientSubscription> subscription)
    {
        subscription.ToTable("ApiClientSubscriptions", table =>
            table.HasCheckConstraint("CK_ApiClientSubscriptions_Active",
                "([IsActive] = 1 AND [EndsAtUtc] IS NULL) OR ([IsActive] = 0 AND [EndsAtUtc] IS NOT NULL)"));
        subscription.Property(x => x.Id).ValueGeneratedNever();
        // One active plan per client (DB design §9).
        subscription.HasIndex(x => x.ApiClientId).IsUnique().HasFilter("[IsActive] = 1");
        subscription.HasOne<SubscriptionPlan>().WithMany().HasForeignKey(x => x.SubscriptionPlanId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ApiCredentialConfiguration : IEntityTypeConfiguration<ApiCredential>
{
    public void Configure(EntityTypeBuilder<ApiCredential> credential)
    {
        credential.ToTable("ApiCredentials", table =>
            table.HasCheckConstraint("CK_ApiCredentials_Revoked",
                "([RevokedAtUtc] IS NULL AND [RevokedBy] IS NULL) OR ([RevokedAtUtc] IS NOT NULL AND [RevokedBy] IS NOT NULL)"));
        // Two admins revoking or rotating the same key at once: the second save loses (409), not a silent double.
        credential.HasRowVersion();
        credential.Property(x => x.Id).ValueGeneratedNever();
        credential.Property(x => x.KeyId).HasMaxLength(ApiKeyFormat.KeyIdLength).IsUnicode(false).IsFixedLength();
        credential.Property(x => x.SecretHash).HasMaxLength(32).IsFixedLength(); // HMAC-SHA256: 32 bytes
        credential.Property(x => x.Hint).HasMaxLength(ApiKeyFormat.HintLength).IsUnicode(false).IsFixedLength();
        credential.Property(x => x.RevokeReason).HasMaxLength(ApiCredential.RevokeReasonMaxLength);
        credential.HasIndex(x => x.KeyId).IsUnique(); // the lookup when a key is used (P4-2)
        credential.HasIndex(x => x.ApiClientId);
        credential.HasOne<ApiClient>().WithMany().HasForeignKey(x => x.ApiClientId).OnDelete(DeleteBehavior.Restrict);
        credential.HasOne<ApiCredential>().WithMany().HasForeignKey(x => x.ReplacedByCredentialId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AdminAuditRecordConfiguration : IEntityTypeConfiguration<AdminAuditRecord>
{
    public void Configure(EntityTypeBuilder<AdminAuditRecord> record)
    {
        record.ToTable("AdminAuditRecords");
        record.Property(x => x.Id).UseIdentityColumn();
        record.Property(x => x.Action).HasConversion<string>().HasMaxLength(32);
        record.Property(x => x.EntityType).HasMaxLength(32);
        record.Property(x => x.EntityId).HasMaxLength(64);
        record.Property(x => x.Details).HasMaxLength(AdminAuditRecord.DetailsMaxLength);
        record.Property(x => x.CorrelationId).HasMaxLength(64);
        record.HasIndex(x => new { x.ApiClientId, x.OccurredAtUtc });
        record.HasOne<ApiClient>().WithMany().HasForeignKey(x => x.ApiClientId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ApiUsageRecordConfiguration : IEntityTypeConfiguration<ApiUsageRecord>
{
    public void Configure(EntityTypeBuilder<ApiUsageRecord> usage)
    {
        usage.ToTable("ApiUsageRecords", table =>
        {
            table.HasCheckConstraint("CK_ApiUsageRecords_StatusCode", "[StatusCode] BETWEEN 100 AND 599");
            table.HasCheckConstraint("CK_ApiUsageRecords_Counts", "[DurationMs] >= 0 AND [Units] >= 0");
        });
        usage.Property(x => x.Id).UseIdentityColumn();
        usage.Property(x => x.HttpMethod).HasMaxLength(ApiUsageRecord.HttpMethodMaxLength).IsUnicode(false);
        usage.Property(x => x.RouteTemplate).HasMaxLength(ApiUsageRecord.RouteTemplateMaxLength);
        // Reports read one client's recent rows (DB design §9); the purge deletes the oldest rows of everyone.
        usage.HasIndex(x => new { x.ApiClientId, x.OccurredAtUtc }).IsDescending(false, true);
        usage.HasIndex(x => x.OccurredAtUtc);
        usage.HasOne<ApiClient>().WithMany().HasForeignKey(x => x.ApiClientId).OnDelete(DeleteBehavior.Restrict);
        usage.HasOne<ApiCredential>().WithMany().HasForeignKey(x => x.ApiCredentialId).OnDelete(DeleteBehavior.Restrict);
    }
}
