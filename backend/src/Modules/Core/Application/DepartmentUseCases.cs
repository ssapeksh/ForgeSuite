using ForgeSuite.BuildingBlocks.Concurrency;
using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.Core.Domain;

namespace ForgeSuite.Modules.Core.Application;

public sealed record CreateDepartmentCommand(string Code, string Name, int? ParentDepartmentId);

public sealed class CreateDepartment(IOrganizationStore store)
{
    public async Task<Department> HandleAsync(CreateDepartmentCommand command, CancellationToken cancellationToken)
    {
        if (await store.DepartmentCodeExistsAsync(command.Code.Trim().ToUpperInvariant(), cancellationToken))
            throw new DomainRuleViolationException("department.code_taken", $"A department with code '{command.Code}' already exists.");

        var parent = command.ParentDepartmentId is { } parentId ? await store.RequireDepartmentAsync(parentId, cancellationToken) : null;
        var department = new Department(command.Code, command.Name, parent);

        store.Add(department);
        await store.SaveChangesAsync(cancellationToken);
        return department;
    }
}

/// <summary>Rename and/or move. <see cref="IfMatch"/> is the version the admin edited (required by the API, P6-4b).</summary>
public sealed record UpdateDepartmentCommand(int Id, string Name, int? ParentDepartmentId, IfMatch? IfMatch = null);

public sealed class UpdateDepartment(IOrganizationStore store)
{
    public async Task<Department> HandleAsync(UpdateDepartmentCommand command, CancellationToken cancellationToken)
    {
        var department = await store.RequireDepartmentAsync(command.Id, cancellationToken);
        store.EnsureVersion(department, command.IfMatch, "department");
        department.Rename(command.Name);

        // Same write-skew risk as reporting lines (ISSUE-024): moves take turns, renames don't wait.
        await using var tree = command.ParentDepartmentId != department.ParentDepartmentId
            ? await store.LockStructureAsync(OrgStructure.DepartmentTree, cancellationToken)
            : null;

        if (tree is not null)
        {
            Department? newParent = null;
            IReadOnlyList<int> newParentAncestors = [];
            if (command.ParentDepartmentId is { } parentId)
            {
                newParent = await store.RequireDepartmentAsync(parentId, cancellationToken);
                newParentAncestors = await store.GetDepartmentAncestorIdsAsync(parentId, cancellationToken);
            }

            department.MoveTo(newParent, newParentAncestors);
        }

        await store.SaveChangesAsync(cancellationToken);
        if (tree is not null)
            await tree.CommitAsync(cancellationToken);
        return department;
    }
}

public sealed class DeactivateDepartment(IOrganizationStore store)
{
    public async Task<Department> HandleAsync(int id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var department = await store.RequireDepartmentAsync(id, cancellationToken);
        store.EnsureVersion(department, ifMatch, "department");
        department.Deactivate(
            hasActiveChildren: await store.HasActiveChildDepartmentsAsync(id, cancellationToken),
            hasActivePositions: await store.HasActivePositionsAsync(id, cancellationToken));

        await store.SaveChangesAsync(cancellationToken);
        return department;
    }
}

/// <summary>Inactive → active again (P6-4b). The parent, if any, must be active.</summary>
public sealed class ReactivateDepartment(IOrganizationStore store)
{
    public async Task<Department> HandleAsync(int id, IfMatch? ifMatch, CancellationToken cancellationToken)
    {
        var department = await store.RequireDepartmentAsync(id, cancellationToken);
        store.EnsureVersion(department, ifMatch, "department");
        var parent = department.ParentDepartmentId is { } parentId ? await store.RequireDepartmentAsync(parentId, cancellationToken) : null;
        department.Reactivate(parent);

        await store.SaveChangesAsync(cancellationToken);
        return department;
    }
}

internal static class OrganizationStoreExtensions
{
    public static async Task<Department> RequireDepartmentAsync(this IOrganizationStore store, int id, CancellationToken cancellationToken) =>
        await store.FindDepartmentAsync(id, cancellationToken)
        ?? throw new DomainNotFoundException("department.not_found", $"Department {id} doesn't exist.");

    public static async Task<Position> RequirePositionAsync(this IOrganizationStore store, int id, CancellationToken cancellationToken) =>
        await store.FindPositionAsync(id, cancellationToken)
        ?? throw new DomainNotFoundException("position.not_found", $"Position {id} doesn't exist.");
}
