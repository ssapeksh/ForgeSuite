using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Infrastructure.Persistence;

internal sealed class OrganizationStore(CoreDbContext db) : IOrganizationStore
{
    // Guards the walk-up loops against bad data (a cycle that slipped past the domain checks).
    internal const int MaxDepth = 64;

    public Task<Department?> FindDepartmentAsync(int id, CancellationToken cancellationToken) =>
        db.Departments.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<bool> DepartmentCodeExistsAsync(string code, CancellationToken cancellationToken) =>
        db.Departments.AnyAsync(x => x.Code == code, cancellationToken);

    public async Task<IReadOnlyList<int>> GetDepartmentAncestorIdsAsync(int departmentId, CancellationToken cancellationToken)
    {
        var ancestors = new List<int>();
        var parentId = await ParentOfAsync(departmentId);
        while (parentId is { } current && ancestors.Count < MaxDepth)
        {
            ancestors.Add(current);
            parentId = await ParentOfAsync(current);
        }

        return ancestors;

        Task<int?> ParentOfAsync(int id) =>
            db.Departments.Where(x => x.Id == id).Select(x => x.ParentDepartmentId).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<bool> HasActiveChildDepartmentsAsync(int departmentId, CancellationToken cancellationToken) =>
        db.Departments.AnyAsync(x => x.ParentDepartmentId == departmentId && x.IsActive, cancellationToken);

    public Task<bool> HasActivePositionsAsync(int departmentId, CancellationToken cancellationToken) =>
        db.Positions.AnyAsync(x => x.DepartmentId == departmentId && x.IsActive, cancellationToken);

    public void Add(Department department) => db.Departments.Add(department);

    public Task<Position?> FindPositionAsync(int id, CancellationToken cancellationToken) =>
        db.Positions.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyList<int>> GetReportingChainIdsAsync(int positionId, CancellationToken cancellationToken)
    {
        var chain = new List<int>();
        var managerId = await ManagerOfAsync(positionId);
        while (managerId is { } current && chain.Count < MaxDepth)
        {
            chain.Add(current);
            managerId = await ManagerOfAsync(current);
        }

        return chain;

        Task<int?> ManagerOfAsync(int id) =>
            db.Positions.Where(x => x.Id == id).Select(x => x.ReportsToPositionId).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<bool> HasActiveHoldersAsync(int positionId, CancellationToken cancellationToken) =>
        db.PositionAssignments.AnyAsync(x => x.PositionId == positionId && x.EndsOnUtc == null, cancellationToken);

    public Task<bool> HasActiveReportsAsync(int positionId, CancellationToken cancellationToken) =>
        db.Positions.AnyAsync(x => x.ReportsToPositionId == positionId && x.IsActive, cancellationToken);

    public void Add(Position position) => db.Positions.Add(position);

    public async Task<UserAssignments> GetUserAssignmentsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var active = await db.PositionAssignments
            .Where(x => x.UserId == userId && x.EndsOnUtc == null)
            .ToListAsync(cancellationToken);
        return new UserAssignments(userId, active);
    }

    public Task<PositionAssignment?> FindAssignmentAsync(int id, CancellationToken cancellationToken) =>
        db.PositionAssignments.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void Add(PositionAssignment assignment) => db.PositionAssignments.Add(assignment);

    public Task<AppUser?> FindUserAsync(Guid id, CancellationToken cancellationToken) =>
        db.AppUsers.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<bool> SubjectExistsAsync(string externalSubjectId, CancellationToken cancellationToken) =>
        db.AppUsers.AnyAsync(x => x.ExternalSubjectId == externalSubjectId, cancellationToken);

    public void Add(AppUser user) => db.AppUsers.Add(user);

    /// <summary>
    /// Saves, writing primary-flag demotions before promotions. The filtered unique index allows one active
    /// primary per user and SQL Server checks it after every statement, so if EF happened to send
    /// "B becomes primary" before "A stops being primary", the save would fail. Two passes in one
    /// transaction keep the database valid after every statement.
    /// </summary>
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        var promotions = db.ChangeTracker.Entries<PositionAssignment>()
            .Where(e => e.Entity.IsPrimary
                && (e.State == EntityState.Added
                    || (e.State == EntityState.Modified && !e.Property(x => x.IsPrimary).OriginalValue)))
            .Select(e => e.Entity)
            .ToList();

        if (promotions.Count == 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var assignment in promotions)
            assignment.SetPrimary(false);
        await db.SaveChangesAsync(cancellationToken); // pass 1: demotions (and new rows, not yet primary)

        foreach (var assignment in promotions)
            assignment.SetPrimary(true);
        await db.SaveChangesAsync(cancellationToken); // pass 2: promotions
        await transaction.CommitAsync(cancellationToken);
    }
}
