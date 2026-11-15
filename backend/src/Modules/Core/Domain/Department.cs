using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.Core.Domain;

/// <summary>An organisational unit. Departments form a tree through <see cref="ParentDepartmentId"/> (ADR-009).</summary>
public sealed class Department : IAuditable
{
    private Department()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    public Department(string code, string name, Department? parent)
    {
        if (parent is { IsActive: false })
            throw new DomainRuleViolationException("department.parent_inactive", "A department can't be created under an inactive department.");

        Code = code.Trim().ToUpperInvariant();
        Name = name.Trim();
        ParentDepartmentId = parent?.Id;
        IsActive = true;
    }

    public int Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }
    public int? ParentDepartmentId { get; private set; }
    public bool IsActive { get; private set; }

    /// <summary>Who created it and who changed it last: filled when it's saved (IAuditable, P6-4b).</summary>
    public Guid CreatedBy { get; private set; }

    public Guid UpdatedBy { get; private set; }

    public void Rename(string name) => Name = name.Trim();

    /// <summary>
    /// Moves this department under <paramref name="newParent"/> (or to the top level when null).
    /// <paramref name="newParentAncestorIds"/> are the new parent's ancestors, nearest first; if this
    /// department is the new parent or one of its ancestors, the move would create a cycle.
    /// </summary>
    public void MoveTo(Department? newParent, IReadOnlyCollection<int> newParentAncestorIds)
    {
        if (newParent is null)
        {
            ParentDepartmentId = null;
            return;
        }

        if (newParent.Id == Id || newParentAncestorIds.Contains(Id))
            throw new DomainRuleViolationException("department.cycle", "A department can't be moved under itself or one of its own sub-departments.");
        if (!newParent.IsActive)
            throw new DomainRuleViolationException("department.parent_inactive", "A department can't be moved under an inactive department.");

        ParentDepartmentId = newParent.Id;
    }

    public void Deactivate(bool hasActiveChildren, bool hasActivePositions)
    {
        if (hasActiveChildren)
            throw new DomainRuleViolationException("department.has_active_children", "Deactivate or move the sub-departments first.");
        if (hasActivePositions)
            throw new DomainRuleViolationException("department.has_active_positions", "Deactivate or move the department's positions first.");

        IsActive = false;
    }

    /// <summary>Back in use (P6-4b). Its parent has to be active: an active department under an inactive one would be hidden.</summary>
    public void Reactivate(Department? parent)
    {
        if (parent is { IsActive: false })
            throw new DomainRuleViolationException("department.parent_inactive", "Reactivate the parent department first.");
        IsActive = true;
    }
}
