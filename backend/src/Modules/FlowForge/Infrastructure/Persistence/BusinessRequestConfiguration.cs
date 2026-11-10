using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.FlowForge.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence;

internal sealed class BusinessRequestConfiguration : IEntityTypeConfiguration<BusinessRequest>
{
    public void Configure(EntityTypeBuilder<BusinessRequest> request)
    {
        request.ToTable("BusinessRequests", t => t.HasCheckConstraint("CK_BusinessRequests_Amount", "[Amount] IS NULL OR [Amount] >= 0"));
        request.HasKey(x => x.Id);
        // One version for the whole aggregate: every change to the request or its steps also updates this row
        // (UpdatedAtUtc), so two decisions racing on the same request can't both be saved (ADR-004).
        request.HasRowVersion();
        request.Property(x => x.Title).HasMaxLength(BusinessRequest.TitleMaxLength).IsRequired();
        request.Property(x => x.Description).HasMaxLength(BusinessRequest.DescriptionMaxLength).IsRequired();
        request.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        request.Property(x => x.CreatedAtUtc).IsRequired();
        request.Property(x => x.UpdatedAtUtc).IsRequired();
        request.Property(x => x.Amount).HasPrecision(18, 2);
        request.Property(x => x.ApprovalFlowKey).HasMaxLength(ApprovalFlow.MaxKeyLength);

        // Database defaults so rows that existed before this migration (and raw SQL inserts) get sensible values.
        // Sentinels: EF leaves a column out of the INSERT when the value equals the sentinel, letting the
        // database default apply. The CLR default for Priority is Low, so without a sentinel no one could ever
        // save a Low request: it would silently become Normal. -1 never occurs, so EF always sends the value.
        request.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16)
            .HasDefaultValue(RequestPriority.Normal).HasSentinel((RequestPriority)(-1));
        request.Property(x => x.RequestTypeId).HasDefaultValue(RequestType.GeneralId).HasSentinel(0);

        request.HasOne<RequestType>().WithMany().HasForeignKey(x => x.RequestTypeId).OnDelete(DeleteBehavior.NoAction);

        // Approval steps belong to the request (same aggregate, same schema), so they're deleted with it.
        request.HasMany(x => x.ApprovalSteps).WithOne()
            .HasForeignKey(x => x.BusinessRequestId).OnDelete(DeleteBehavior.Cascade);
        request.Navigation(x => x.ApprovalSteps).HasField("_approvalSteps").UsePropertyAccessMode(PropertyAccessMode.Field);
        request.Ignore(x => x.CurrentStep);

        // Stock lines are part of the request (ADR-008): replaced as a whole while it's a draft, so a removed line is
        // deleted, and they go with it.
        request.HasMany(x => x.Lines).WithOne()
            .HasForeignKey(x => x.BusinessRequestId).OnDelete(DeleteBehavior.Cascade);
        request.Navigation(x => x.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);

        // History is append-only and never deleted with the request (DB design rule 4: no hard deletes).
        request.HasMany(x => x.History).WithOne()
            .HasForeignKey(x => x.BusinessRequestId).OnDelete(DeleteBehavior.Restrict);
        request.Navigation(x => x.History).HasField("_history").UsePropertyAccessMode(PropertyAccessMode.Field);

        request.HasIndex(x => x.Status);
        request.HasIndex(x => x.CreatedAtUtc);
        request.HasIndex(x => x.CreatedBy);
    }
}

internal sealed class RequestApprovalStepConfiguration : IEntityTypeConfiguration<RequestApprovalStep>
{
    public void Configure(EntityTypeBuilder<RequestApprovalStep> step)
    {
        step.ToTable("RequestApprovalSteps");
        step.HasKey(x => x.Id);
        step.Property(x => x.Name).HasMaxLength(200).IsRequired();
        step.Property(x => x.Note).HasMaxLength(1000);
        step.Property(x => x.Comment).HasMaxLength(RequestHistoryEntry.MaxTextLength);
        step.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();

        step.HasIndex(x => new { x.BusinessRequestId, x.StepNumber }).IsUnique();
        // "What is waiting for my positions?" (awaiting-my-approval).
        step.HasIndex(x => new { x.ApproverPositionId, x.Status });
        // "Which requests did I decide?" (visibility rule 3, ADR-013). Most steps are undecided, so only decided ones are indexed.
        step.HasIndex(x => x.DecidedBy).HasFilter("[DecidedBy] IS NOT NULL");
    }
}

internal sealed class RequestLineConfiguration : IEntityTypeConfiguration<RequestLine>
{
    public void Configure(EntityTypeBuilder<RequestLine> line)
    {
        line.ToTable("RequestLines", t => t.HasCheckConstraint("CK_RequestLines_Quantity", "[Quantity] > 0"));
        line.HasKey(x => x.Id);
        line.Property(x => x.Quantity).HasPrecision(RequestLine.QuantityPrecision, RequestLine.QuantityScale);

        // ProductId, WarehouseId and ReservationId are StockPilot ids: no foreign keys across schemas (DB design rule 2).
        line.HasIndex(x => new { x.BusinessRequestId, x.LineNumber }).IsUnique();
        line.HasIndex(x => new { x.BusinessRequestId, x.ProductId, x.WarehouseId }).IsUnique();
    }
}

internal sealed class RequestHistoryEntryConfiguration : IEntityTypeConfiguration<RequestHistoryEntry>
{
    public void Configure(EntityTypeBuilder<RequestHistoryEntry> entry)
    {
        entry.ToTable("RequestHistory");
        entry.HasKey(x => x.Id);
        entry.Property(x => x.Action).HasConversion<string>().HasMaxLength(32).IsRequired();
        entry.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(32);
        entry.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
        entry.Property(x => x.Comment).HasMaxLength(RequestHistoryEntry.MaxTextLength);
        entry.Property(x => x.Details).HasMaxLength(RequestHistoryEntry.MaxTextLength);
        entry.Property(x => x.OccurredAtUtc).IsRequired();

        // The timeline of one request (DB design §indexes).
        entry.HasIndex(x => new { x.BusinessRequestId, x.OccurredAtUtc });
    }
}

internal sealed class RequestTypeConfiguration : IEntityTypeConfiguration<RequestType>
{
    public void Configure(EntityTypeBuilder<RequestType> type)
    {
        type.ToTable("RequestTypes");
        type.HasKey(x => x.Id);
        type.Property(x => x.Id).ValueGeneratedNever();
        type.Property(x => x.Code).HasMaxLength(32).IsRequired();
        type.Property(x => x.Name).HasMaxLength(100).IsRequired();
        type.HasIndex(x => x.Code).IsUnique();

        // Reference data: the same in every environment, so it belongs in the migration (unlike demo data).
        type.HasData(RequestType.Seed.Select(t => new { t.Id, t.Code, t.Name, t.RequiresStock, t.IsActive }));
    }
}
