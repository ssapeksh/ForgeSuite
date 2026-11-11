using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.IncidentHub.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence;

// Reference data lives in the migration (HasData): every environment needs the same rows with the same ids.

internal sealed class IncidentCategoryConfiguration : IEntityTypeConfiguration<IncidentCategory>
{
    public void Configure(EntityTypeBuilder<IncidentCategory> category)
    {
        category.ToTable("IncidentCategories");
        category.Property(x => x.Id).ValueGeneratedNever();
        category.Property(x => x.Code).HasMaxLength(32);
        category.Property(x => x.Name).HasMaxLength(100);
        category.HasIndex(x => x.Code).IsUnique();
        category.HasData(IncidentCategory.Seed.Select(c => new { c.Id, c.Code, c.Name, c.IsActive }));
    }
}

internal sealed class SlaPolicyConfiguration : IEntityTypeConfiguration<SlaPolicy>
{
    public void Configure(EntityTypeBuilder<SlaPolicy> policy)
    {
        policy.ToTable("SlaPolicies", table =>
        {
            table.HasCheckConstraint("CK_SlaPolicies_Response", "[ResponseTargetMinutes] > 0");
            table.HasCheckConstraint("CK_SlaPolicies_Resolution", "[ResolutionTargetMinutes] >= [ResponseTargetMinutes]");
        });
        policy.Property(x => x.Id).ValueGeneratedNever();
        policy.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16);
        // One enabled policy per priority and category; SQL Server treats NULL as a value in a unique index, so this
        // also allows exactly one enabled default (no category) per priority (DB design §9).
        policy.HasIndex(x => new { x.Priority, x.CategoryId }).IsUnique().HasFilter("[IsEnabled] = 1");
        policy.HasOne<IncidentCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        policy.HasData(SlaPolicy.Seed.Select(p => new
        {
            p.Id, p.Priority, p.CategoryId, p.ResponseTargetMinutes, p.ResolutionTargetMinutes, p.IsEnabled, p.EffectiveFromUtc,
        }));
    }
}

internal sealed class EscalationLevelConfiguration : IEntityTypeConfiguration<EscalationLevel>
{
    public void Configure(EntityTypeBuilder<EscalationLevel> level)
    {
        level.ToTable("EscalationLevels", table => table.HasCheckConstraint("CK_EscalationLevels_TriggerPercent", "[TriggerPercent] > 0"));
        level.Property(x => x.Id).ValueGeneratedNever();
        level.Property(x => x.Name).HasMaxLength(50);
        level.HasIndex(x => x.Stage).IsUnique();
        level.HasData(EscalationLevel.Seed.Select(l => new { l.Id, l.Stage, l.Name, l.TriggerPercent, l.IsActive }));
    }
}

internal sealed class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> incident)
    {
        incident.ToTable("Incidents", table =>
        {
            // Both deadlines or neither (no policy applied), and never resolution before response. The explicit
            // IS NOT NULL on both matters: a CHECK only rejects FALSE, and "NULL >= x" is UNKNOWN, which passes.
            table.HasCheckConstraint("CK_Incidents_Deadlines",
                "([ResponseDueAtUtc] IS NULL AND [ResolutionDueAtUtc] IS NULL) OR "
                + "([ResponseDueAtUtc] IS NOT NULL AND [ResolutionDueAtUtc] IS NOT NULL AND [ResolutionDueAtUtc] >= [ResponseDueAtUtc])");
            // A source is both columns or neither (ADR-008).
            table.HasCheckConstraint("CK_Incidents_Source",
                "([SourceModule] IS NULL AND [SourceReference] IS NULL) OR ([SourceModule] IS NOT NULL AND [SourceReference] IS NOT NULL)");
        });
        incident.HasRowVersion();
        incident.Property(x => x.Id).ValueGeneratedNever();
        incident.Property(x => x.IncidentNumber)
            .HasDefaultValueSql($"NEXT VALUE FOR [{IncidentHubDbContext.Schema}].[{IncidentHubDbContext.IncidentNumbersSequence}]")
            .ValueGeneratedOnAdd(); // the database assigns it; EF reads it back after the INSERT
        incident.HasIndex(x => x.IncidentNumber).IsUnique();
        incident.Ignore(x => x.Number);
        incident.Ignore(x => x.IsOpen);
        incident.Property(x => x.Title).HasMaxLength(Incident.TitleMaxLength);
        incident.Property(x => x.Description).HasMaxLength(Incident.DescriptionMaxLength);
        incident.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16);
        incident.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
        incident.Property(x => x.SourceModule).HasMaxLength(Incident.SourceModuleMaxLength);
        incident.Property(x => x.SourceReference).HasMaxLength(Incident.SourceReferenceMaxLength);
        // ADR-008 decision 6a: one incident per source that isn't Closed, so repeated or racing reports of the same problem
        // add to one incident. Once it's Closed, the next report opens a new one.
        incident.HasIndex(x => new { x.SourceModule, x.SourceReference }).IsUnique()
            .HasFilter("[Status] <> N'Closed' AND [SourceReference] IS NOT NULL")
            .HasDatabaseName("UX_Incidents_OpenSource");

        incident.HasOne<IncidentCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        incident.HasOne<SlaPolicy>().WithMany().HasForeignKey(x => x.SlaPolicyId).OnDelete(DeleteBehavior.Restrict);

        // "My incidents", "assigned to me", and the open-by-deadline queue (overdue filter, P3-2 escalation).
        incident.HasIndex(x => new { x.ReportedBy, x.CreatedAtUtc }).IsDescending(false, true);
        incident.HasIndex(x => x.AssigneeId).HasFilter("[AssigneeId] IS NOT NULL");
        incident.HasIndex(x => new { x.Status, x.ResolutionDueAtUtc });

        // History is append-only and never deleted with the incident (DB design rule 4: no hard deletes).
        incident.HasMany(x => x.StatusHistory).WithOne().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.Restrict);
        incident.Navigation(x => x.StatusHistory).HasField("_statusHistory").UsePropertyAccessMode(PropertyAccessMode.Field);
        incident.HasMany(x => x.AssignmentHistory).WithOne().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.Restrict);
        incident.Navigation(x => x.AssignmentHistory).HasField("_assignmentHistory").UsePropertyAccessMode(PropertyAccessMode.Field);
        incident.HasMany(x => x.Comments).WithOne().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.Restrict);
        incident.Navigation(x => x.Comments).HasField("_comments").UsePropertyAccessMode(PropertyAccessMode.Field);
        incident.HasMany(x => x.Escalations).WithOne().HasForeignKey(x => x.IncidentId).OnDelete(DeleteBehavior.Restrict);
        incident.Navigation(x => x.Escalations).HasField("_escalations").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class EscalationRecordConfiguration : IEntityTypeConfiguration<EscalationRecord>
{
    public void Configure(EntityTypeBuilder<EscalationRecord> record)
    {
        record.ToTable("EscalationRecords", table =>
        {
            table.HasCheckConstraint("CK_EscalationRecords_Stage", "[Stage] > 0");
            // The job has no actor; a person escalating by hand always does.
            table.HasCheckConstraint("CK_EscalationRecords_Actor",
                "([TriggeredBy] = N'System' AND [ActorId] IS NULL) OR ([TriggeredBy] = N'Manual' AND [ActorId] IS NOT NULL)");
        });
        record.Property(x => x.Id).UseIdentityColumn();
        record.Property(x => x.TargetType).HasConversion<string>().HasMaxLength(16);
        record.Property(x => x.TriggeredBy).HasConversion<string>().HasMaxLength(16);
        record.Property(x => x.Action).HasMaxLength(EscalationRecord.ActionMaxLength);

        // THE idempotency guarantee (DB design §9): each stage of each target of each incident is recorded once, however
        // many job runs, API instances or people try at the same moment. The losers get a duplicate-key error and skip.
        record.HasIndex(x => new { x.IncidentId, x.TargetType, x.Stage }).IsUnique();
        // "Escalated to one of my positions" (visibility, escalated-to-me).
        record.HasIndex(x => x.TargetPositionId).HasFilter("[TargetPositionId] IS NOT NULL");
        record.HasOne<EscalationLevel>().WithMany().HasForeignKey(x => x.EscalationLevelId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class IncidentAssignmentChangeConfiguration : IEntityTypeConfiguration<IncidentAssignmentChange>
{
    public void Configure(EntityTypeBuilder<IncidentAssignmentChange> change)
    {
        change.ToTable("IncidentAssignmentHistory");
        change.Property(x => x.Id).UseIdentityColumn();
        change.HasIndex(x => new { x.IncidentId, x.OccurredAtUtc });
    }
}

internal sealed class IncidentCommentConfiguration : IEntityTypeConfiguration<IncidentComment>
{
    public void Configure(EntityTypeBuilder<IncidentComment> comment)
    {
        comment.ToTable("IncidentComments", table => table.HasCheckConstraint("CK_IncidentComments_Body", "LEN([Body]) > 0"));
        comment.Property(x => x.Id).UseIdentityColumn();
        comment.Property(x => x.Body).HasMaxLength(IncidentComment.BodyMaxLength);
        comment.HasIndex(x => new { x.IncidentId, x.CreatedAtUtc });
    }
}

internal sealed class IncidentStatusChangeConfiguration : IEntityTypeConfiguration<IncidentStatusChange>
{
    public void Configure(EntityTypeBuilder<IncidentStatusChange> change)
    {
        change.ToTable("IncidentStatusHistory");
        change.Property(x => x.Id).UseIdentityColumn();
        change.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(16);
        change.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(16);
        change.Property(x => x.Note).HasMaxLength(IncidentStatusChange.NoteMaxLength);
        change.HasIndex(x => new { x.IncidentId, x.OccurredAtUtc }); // the timeline
    }
}
