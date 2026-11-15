using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.Modules.Core.Domain;

namespace ForgeSuite.Modules.Core.Application;

public sealed record CreatePositionCommand(int DepartmentId, string Title, int Rank, int? ReportsToPositionId);

public sealed class CreatePosition(IOrganizationStore store)
{
    public async Task<Position> HandleAsync(CreatePositionCommand command, CancellationToken cancellationToken)
    {
        var department = await store.RequireDepartmentAsync(command.DepartmentId, cancellationToken);
        var reportsTo = command.ReportsToPositionId is { } managerId ? await store.RequirePositionAsync(managerId, cancellationToken) : null;

        // A brand-new position has no reports yet, so it can't close a loop.
        var position = new Position(department, command.Title, command.Rank, reportsTo);
        store.Add(position);
        await store.SaveChangesAsync(cancellationToken);
        return position;
    }
}

/// <summary>Title, rank, department and reports-to. <see cref="IfMatch"/> is the version the admin edited (required by the API, P6-4b).</summary>
public sealed record UpdatePositionCommand(int Id, int DepartmentId, string Title, int Rank, int? ReportsToPositionId, IfMatch? IfMatch = null);

public sealed class UpdatePosition(IOrganizationStore store)
{
    public async Task<Position> HandleAsync(UpdatePositionCommand command, CancellationToken cancellationToken)
    {
        var position = await store.RequirePositionAsync(command.Id, cancellationToken);
        store.EnsureVersion(position, command.IfMatch, "position");
        position.Update(command.Title, command.Rank);

        if (command.DepartmentId != position.DepartmentId)
            position.MoveToDepartment(await store.RequireDepartmentAsync(command.DepartmentId, cancellationToken));

        // Re-parenting checks a chain of OTHER rows, so two at once could each pass and together make a loop (write
        // skew, ISSUE-024). The lock makes them take turns; renames and rank changes don't need it.
        await using var reportingLines = command.ReportsToPositionId != position.ReportsToPositionId
            ? await store.LockStructureAsync(OrgStructure.ReportingLines, cancellationToken)
            : null;

        if (reportingLines is not null)
        {
            Position? manager = null;
            IReadOnlyList<int> managerChain = [];
            if (command.ReportsToPositionId is { } managerId)
            {
                manager = await store.RequirePositionAsync(managerId, cancellationToken);
                managerChain = await store.GetReportingChainIdsAsync(managerId, cancellationToken);
            }

            position.ReportTo(manager, managerChain);
        }

        await store.SaveChangesAsync(cancellationToken);
        if (reportingLines is not null)
            await reportingLines.CommitAsync(cancellationToken);
        return position;
    }
}

public sealed class DeactivatePosition(IOrganizationStore store)
{
    public async Task<Position> HandleAsync(int id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var position = await store.RequirePositionAsync(id, cancellationToken);
        store.EnsureVersion(position, ifMatch, "position");
        position.Deactivate(
            hasActiveHolders: await store.HasActiveHoldersAsync(id, cancellationToken),
            hasActiveReports: await store.HasActiveReportsAsync(id, cancellationToken));

        await store.SaveChangesAsync(cancellationToken);
        return position;
    }
}

/// <summary>Inactive → active again (P6-4b). Its department, and the position it reports to (if any), must be active.</summary>
public sealed class ReactivatePosition(IOrganizationStore store)
{
    public async Task<Position> HandleAsync(int id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var position = await store.RequirePositionAsync(id, cancellationToken);
        store.EnsureVersion(position, ifMatch, "position");
        var department = await store.RequireDepartmentAsync(position.DepartmentId, cancellationToken);
        var reportsTo = position.ReportsToPositionId is { } managerId ? await store.RequirePositionAsync(managerId, cancellationToken) : null;
        position.Reactivate(department, reportsTo);

        await store.SaveChangesAsync(cancellationToken);
        return position;
    }
}
