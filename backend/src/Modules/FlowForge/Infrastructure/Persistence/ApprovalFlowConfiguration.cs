using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;

internal sealed class ApprovalFlowConfiguration : IEntityTypeConfiguration<ApprovalFlow>
{
    /// <summary>The default flow as B1 shipped it in code: one step, one level up the reporting line.</summary>
    internal const int DefaultFlowId = 1;

    public void Configure(EntityTypeBuilder<ApprovalFlow> flow)
    {
        flow.ToTable("ApprovalFlows");
        flow.HasKey(x => x.Id);
        // Creating version N+1 updates row N (IsCurrent = 0), so two admins racing can't both succeed (ADR-004).
        flow.HasRowVersion();
        flow.Property(x => x.Key).HasMaxLength(ApprovalFlow.MaxKeyLength).IsRequired();
        flow.Property(x => x.Name).HasMaxLength(ApprovalFlow.MaxNameLength).IsRequired();
        flow.Property(x => x.CreatedAtUtc).IsRequired();
        flow.Ignore(x => x.IsDefault);

        flow.HasMany(x => x.Steps).WithOne()
            .HasForeignKey(x => x.ApprovalFlowId).OnDelete(DeleteBehavior.Cascade);
        flow.Navigation(x => x.Steps).HasField("_steps").UsePropertyAccessMode(PropertyAccessMode.Field);

        // Two admins saving the same flow at once would both create version N+1; this makes the second one fail.
        flow.HasIndex(x => new { x.Key, x.Version }).IsUnique();
        flow.HasIndex(x => new { x.Key, x.IsCurrent });

        // Reference data, like RequestTypes: every environment needs the default flow, so it lives in the migration.
        flow.HasData(new
        {
            Id = DefaultFlowId,
            Key = ApprovalFlow.DefaultKey,
            Name = "Default: manager approval",
            Version = 1,
            IsCurrent = true,
            IsActive = true,
            CreatedAtUtc = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero),
            CreatedBy = AuditActor.System, // seeded by the migration: nobody signed in (P6-5a)
            UpdatedBy = AuditActor.System,
        });
    }
}

internal sealed class ApprovalFlowStepConfiguration : IEntityTypeConfiguration<ApprovalFlowStep>
{
    public void Configure(EntityTypeBuilder<ApprovalFlowStep> step)
    {
        // Each kind uses exactly its own parameter column.
        step.ToTable("ApprovalFlowSteps", t => t.HasCheckConstraint("CK_ApprovalFlowSteps_KindParameters",
            "([Kind] = 'ReportingLine' AND [LevelsUp] IS NOT NULL AND [MinRank] IS NULL AND [PositionId] IS NULL)" +
            " OR ([Kind] = 'UpToRank' AND [MinRank] IS NOT NULL AND [LevelsUp] IS NULL AND [PositionId] IS NULL)" +
            " OR ([Kind] = 'FixedPosition' AND [PositionId] IS NOT NULL AND [LevelsUp] IS NULL AND [MinRank] IS NULL)"));
        step.HasKey(x => x.Id);
        step.Property(x => x.Name).HasMaxLength(ApprovalFlowStep.MaxNameLength).IsRequired();
        step.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        step.Ignore(x => x.Rule);

        step.HasIndex(x => new { x.ApprovalFlowId, x.StepNumber }).IsUnique();

        step.HasData(new
        {
            Id = 1,
            ApprovalFlowId = ApprovalFlowConfiguration.DefaultFlowId,
            StepNumber = 1,
            Name = "Manager approval",
            Kind = ApproverKind.ReportingLine,
            LevelsUp = (int?)1,
        });
    }
}

internal sealed class ApprovalFlowRuleConfiguration : IEntityTypeConfiguration<ApprovalFlowRule>
{
    public void Configure(EntityTypeBuilder<ApprovalFlowRule> rule)
    {
        rule.ToTable("ApprovalFlowRules", t =>
        {
            t.HasCheckConstraint("CK_ApprovalFlowRules_AmountRange",
                "([MinAmount] IS NULL OR [MinAmount] >= 0) AND ([MaxAmount] IS NULL OR [MaxAmount] > 0)" +
                " AND ([MinAmount] IS NULL OR [MaxAmount] IS NULL OR [MinAmount] < [MaxAmount])");
            t.HasCheckConstraint("CK_ApprovalFlowRules_EvaluationOrder", "[EvaluationOrder] >= 1");
        });
        rule.HasKey(x => x.Id);
        rule.HasRowVersion();
        rule.Property(x => x.Name).HasMaxLength(ApprovalFlowRule.MaxNameLength).IsRequired();
        rule.Property(x => x.FlowKey).HasMaxLength(ApprovalFlow.MaxKeyLength).IsRequired();
        rule.Property(x => x.MinAmount).HasPrecision(18, 2);
        rule.Property(x => x.MaxAmount).HasPrecision(18, 2);
        rule.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16);

        // DepartmentId lives in the core schema: no cross-schema foreign key (ADR-003); checked by the use case.
        rule.HasOne<RequestType>().WithMany().HasForeignKey(x => x.RequestTypeId).OnDelete(DeleteBehavior.NoAction);

        // "First match in order wins" needs an unambiguous order among the rules that are in play.
        rule.HasIndex(x => x.EvaluationOrder).IsUnique().HasFilter("[IsActive] = 1");
        rule.HasIndex(x => x.FlowKey);
    }
}
