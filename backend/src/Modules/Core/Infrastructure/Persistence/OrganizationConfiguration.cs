using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.Core.Infrastructure.Persistence;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> department)
    {
        department.ToTable("Departments");
        department.HasKey(x => x.Id);
        department.Property(x => x.Code).HasMaxLength(32).IsRequired();
        department.Property(x => x.Name).HasMaxLength(200).IsRequired();
        department.HasIndex(x => x.Code).IsUnique();
        department.HasRowVersion(); // admin edits are optimistic (ADR-004 amendment, P6-4b)

        // Adjacency list: each department points at its parent (ADR-009). NoAction because a department
        // is deactivated, never deleted, and SQL Server rejects cascades on self-references anyway.
        department.HasOne<Department>().WithMany()
            .HasForeignKey(x => x.ParentDepartmentId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(EntityTypeBuilder<Position> position)
    {
        position.ToTable("Positions", t => t.HasCheckConstraint("CK_Positions_Rank", "[Rank] >= 0"));
        position.HasKey(x => x.Id);
        position.Property(x => x.Title).HasMaxLength(200).IsRequired();
        position.HasRowVersion(); // admin edits are optimistic (ADR-004 amendment, P6-4b)

        position.HasOne<Department>().WithMany()
            .HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.NoAction);
        position.HasOne<Position>().WithMany()
            .HasForeignKey(x => x.ReportsToPositionId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class PositionAssignmentConfiguration : IEntityTypeConfiguration<PositionAssignment>
{
    public void Configure(EntityTypeBuilder<PositionAssignment> assignment)
    {
        assignment.ToTable("PositionAssignments");
        assignment.HasKey(x => x.Id);
        assignment.Property(x => x.StartsOnUtc).IsRequired();
        assignment.Ignore(x => x.IsActive);

        assignment.HasOne<AppUser>().WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        assignment.HasOne<Position>().WithMany()
            .HasForeignKey(x => x.PositionId).OnDelete(DeleteBehavior.NoAction);

        // Backstops for the rules in UserAssignments: at most one active primary per user,
        // and no user holds the same position twice at the same time.
        assignment.HasIndex(x => x.UserId).IsUnique()
            .HasFilter("[IsPrimary] = 1 AND [EndsOnUtc] IS NULL")
            .HasDatabaseName("UX_PositionAssignments_OneActivePrimaryPerUser");
        assignment.HasIndex(x => new { x.UserId, x.PositionId }).IsUnique()
            .HasFilter("[EndsOnUtc] IS NULL")
            .HasDatabaseName("UX_PositionAssignments_OneActivePerUserAndPosition");
        assignment.HasIndex(x => x.PositionId); // "who holds this position?"
    }
}
