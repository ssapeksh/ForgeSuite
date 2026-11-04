using ForgeSuite.Contracts.Organization;
using ForgeSuite.Modules.Core.Domain;
using ForgeSuite.Modules.Core.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.Core.Infrastructure.Organization;

/// <summary>
/// Core's implementation of the cross-module organisation contract (ADR-009). Read-only, no tracking.
/// The walk-up loops issue one small query per level; fine for org charts a few levels deep.
/// </summary>
internal sealed class OrganizationDirectory(CoreDbContext db) : IOrganizationDirectory
{
    // Filter and sort on entity columns BEFORE projecting: EF Core can't translate members of a record
    // that are set through its constructor (AssignmentInfo.IsActive, .IsPrimary) back into SQL (ISSUE-017).
    public async Task<IReadOnlyList<AssignmentInfo>> GetActiveAssignmentsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await AssignmentInfos(db.PositionAssignments
                .Where(x => x.UserId == userId && x.EndsOnUtc == null)
                .OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Id))
            .ToListAsync(cancellationToken);

    public Task<AssignmentInfo?> GetAssignmentAsync(int assignmentId, CancellationToken cancellationToken = default) =>
        AssignmentInfos(db.PositionAssignments.Where(x => x.Id == assignmentId)).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<PositionInChain>> GetReportingChainAsync(int positionId, CancellationToken cancellationToken = default)
    {
        var chain = new List<PositionInChain>();
        var managerId = await db.Positions.AsNoTracking()
            .Where(x => x.Id == positionId).Select(x => x.ReportsToPositionId).SingleOrDefaultAsync(cancellationToken);

        while (managerId is { } currentId && chain.Count < OrganizationStore.MaxDepth)
        {
            var manager = await db.Positions.AsNoTracking()
                .Where(x => x.Id == currentId)
                .Select(x => new { x.Id, x.Title, x.Rank, x.DepartmentId, x.IsActive, x.ReportsToPositionId })
                .SingleAsync(cancellationToken);

            // An inactive position can't approve anything; treat it as vacant so callers skip past it.
            var holders = manager.IsActive ? await GetActiveHoldersAsync(manager.Id, cancellationToken) : [];
            chain.Add(new PositionInChain(manager.Id, manager.Title, manager.Rank, manager.DepartmentId, holders));
            managerId = manager.ReportsToPositionId;
        }

        return chain;
    }

    // Only Active accounts count as holders (ADR-012): a deactivated or pending holder can't use the API, so routing
    // an approval to them would strand it. Their position reads as vacant, and routing skips past it.
    public async Task<IReadOnlyList<Guid>> GetActiveHoldersAsync(int positionId, CancellationToken cancellationToken = default) =>
        await (
            from assignment in db.PositionAssignments.AsNoTracking()
            join user in db.AppUsers.AsNoTracking() on assignment.UserId equals user.Id
            where assignment.PositionId == positionId && assignment.EndsOnUtc == null && user.Status == UserStatus.Active
            orderby assignment.Id
            select assignment.UserId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<int>> GetDepartmentAncestryAsync(int departmentId, CancellationToken cancellationToken = default)
    {
        var ancestry = new List<int>();
        int? currentId = departmentId;
        while (currentId is { } id && ancestry.Count < OrganizationStore.MaxDepth)
        {
            var exists = await db.Departments.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.ParentDepartmentId }).SingleOrDefaultAsync(cancellationToken);
            if (exists is null)
                break;

            ancestry.Add(id);
            currentId = exists.ParentDepartmentId;
        }

        return ancestry;
    }

    public Task<PositionInfo?> GetPositionAsync(int positionId, CancellationToken cancellationToken = default) =>
        db.Positions.AsNoTracking()
            .Where(x => x.Id == positionId)
            .Select(x => new PositionInfo(x.Id, x.Title, x.Rank, x.DepartmentId, x.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<DepartmentInfo?> GetDepartmentAsync(int departmentId, CancellationToken cancellationToken = default) =>
        db.Departments.AsNoTracking()
            .Where(x => x.Id == departmentId)
            .Select(x => new DepartmentInfo(x.Id, x.Code, x.Name, x.ParentDepartmentId, x.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<DepartmentInfo?> GetDepartmentByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalised = code.Trim().ToUpperInvariant(); // how Department stores its code
        return db.Departments.AsNoTracking()
            .Where(x => x.Code == normalised)
            .Select(x => new DepartmentInfo(x.Id, x.Code, x.Name, x.ParentDepartmentId, x.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MemberInfo>> GetActiveMembersAsync(int departmentId, CancellationToken cancellationToken = default)
    {
        // The sub-tree, worked out in memory: org charts have tens of departments, so one small read beats a recursive CTE.
        var parents = await db.Departments.AsNoTracking().Select(x => new { x.Id, x.ParentDepartmentId }).ToListAsync(cancellationToken);
        var subtree = new HashSet<int> { departmentId };
        var grew = true;
        while (grew)
        {
            grew = false;
            foreach (var child in parents.Where(d => d.ParentDepartmentId is { } parent && subtree.Contains(parent)))
                grew |= subtree.Add(child.Id); // true only when the child is new
        }

        var departments = subtree.ToList();
        return await (
            from assignment in db.PositionAssignments.AsNoTracking()
            join position in db.Positions.AsNoTracking() on assignment.PositionId equals position.Id
            join user in db.AppUsers.AsNoTracking() on assignment.UserId equals user.Id
            where assignment.EndsOnUtc == null && position.IsActive && user.Status == UserStatus.Active && departments.Contains(position.DepartmentId)
            orderby user.DisplayName, position.Title
            select new MemberInfo(user.Id, user.DisplayName, position.Id, position.Title, position.DepartmentId)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
            return new Dictionary<Guid, string>();

        var ids = userIds.Distinct().ToList();
        return await db.AppUsers.AsNoTracking().Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName, cancellationToken);
    }

    private IQueryable<AssignmentInfo> AssignmentInfos(IQueryable<Domain.PositionAssignment> assignments) =>
        from assignment in assignments.AsNoTracking()
        join position in db.Positions.AsNoTracking() on assignment.PositionId equals position.Id
        select new AssignmentInfo(assignment.Id, assignment.UserId, assignment.PositionId, position.DepartmentId,
            assignment.IsPrimary, assignment.EndsOnUtc == null);
}
