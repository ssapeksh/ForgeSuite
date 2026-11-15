using System.Data;
using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.Core.Application;
using ForgeSuite.Modules.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace ForgeSuite.Modules.Core.Infrastructure.Persistence;

internal sealed class OrganizationStore(CoreDbContext db, IOptions<OrganizationOptions> options) : IOrganizationStore
{
    /// <summary>sp_getapplock resource names. Fixed strings: every process that edits a tree must use the same one.</summary>
    internal static string ResourceFor(OrgStructure structure) => structure switch
    {
        OrgStructure.DepartmentTree => "core.department-tree",
        OrgStructure.ReportingLines => "core.reporting-lines",
        _ => throw new ArgumentOutOfRangeException(nameof(structure)),
    };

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

    public async Task<IStructureLock> LockStructureAsync(OrgStructure structure, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Take the structure lock before starting any other transaction.");

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // An application lock is a named lock in SQL Server's lock manager, not on any row. Owned by the
            // transaction, it's released on commit or rollback, so it can't leak past this unit of work.
            var connection = db.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText =
                "DECLARE @result int; " +
                "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeoutMs; " +
                "SELECT @result;";
            AddParameter(command, "@resource", ResourceFor(structure));
            AddParameter(command, "@timeoutMs", (int)options.Value.StructureLockTimeout.TotalMilliseconds);

            // 0 = granted, 1 = granted after waiting; negative = not granted (-1 timeout, -2 cancelled,
            // -3 deadlock victim, -999 error). Ignoring this would silently run WITHOUT the lock.
            var result = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
            if (result < 0)
                throw new DomainRuleViolationException("org.change_in_progress",
                    "Another change to the organisation structure is being saved. Try again.");

            return new StructureLock(transaction);
        }
        catch
        {
            await transaction.DisposeAsync(); // rolls back
            throw;
        }

        static void AddParameter(IDbCommand command, string name, object value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }

    private sealed class StructureLock(IDbContextTransaction transaction) : IStructureLock
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync(); // without a commit: rollback, lock released
    }

    /// <summary>
    /// Saves, writing primary-flag demotions before promotions. The filtered unique index allows one active
    /// primary per user and SQL Server checks it after every statement, so if EF happened to send
    /// "B becomes primary" before "A stops being primary", the save would fail. Two passes in one
    /// transaction keep the database valid after every statement.
    /// </summary>
    public void EnsureVersion(object entity, IfMatch? ifMatch, string what) => db.EnsureMatches(entity, ifMatch, what);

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

        // Inside a structure lock the caller's transaction already covers both passes, and owns the commit.
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        foreach (var assignment in promotions)
            assignment.SetPrimary(false);
        await db.SaveChangesAsync(cancellationToken); // pass 1: demotions (and new rows, not yet primary)

        foreach (var assignment in promotions)
            assignment.SetPrimary(true);
        await db.SaveChangesAsync(cancellationToken); // pass 2: promotions
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);
    }
}
