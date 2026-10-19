using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.Core.Domain;

/// <summary>
/// A seat in a department's hierarchy (e.g. "Infra Team Lead"). Positions report to positions through
/// <see cref="ReportsToPositionId"/>, possibly in a parent department; people hold positions through
/// assignments, so the hierarchy survives people joining and leaving (ADR-009).
/// </summary>
public sealed class Position
{
    private Position()
    {
        Title = string.Empty;
    }

    public Position(Department department, string title, int rank, Position? reportsTo)
    {
        if (!department.IsActive)
            throw new DomainRuleViolationException("position.department_inactive", "Positions can't be created in an inactive department.");
        EnsureReportsToIsUsable(reportsTo);

        DepartmentId = department.Id;
        Title = title.Trim();
        Rank = rank;
        ReportsToPositionId = reportsTo?.Id;
        IsActive = true;
    }

    public int Id { get; private set; }
    public int DepartmentId { get; private set; }
    public string Title { get; private set; }

    /// <summary>Seniority: higher means more senior. Approval rules can require a minimum rank.</summary>
    public int Rank { get; private set; }

    public int? ReportsToPositionId { get; private set; }
    public bool IsActive { get; private set; }

    public void Update(string title, int rank)
    {
        Title = title.Trim();
        Rank = rank;
    }

    public void MoveToDepartment(Department department)
    {
        if (!department.IsActive)
            throw new DomainRuleViolationException("position.department_inactive", "Positions can't be moved into an inactive department.");
        DepartmentId = department.Id;
    }

    /// <summary>
    /// Changes who this position reports to. <paramref name="newManagerChainIds"/> are the positions above
    /// the new manager, nearest first; if this position is among them the reporting chain would loop.
    /// </summary>
    public void ReportTo(Position? newManager, IReadOnlyCollection<int> newManagerChainIds)
    {
        if (newManager is not null && (newManager.Id == Id || newManagerChainIds.Contains(Id)))
            throw new DomainRuleViolationException("position.cycle", "A position can't report to itself or to a position that reports to it.");
        EnsureReportsToIsUsable(newManager);

        ReportsToPositionId = newManager?.Id;
    }

    public void Deactivate(bool hasActiveHolders, bool hasActiveReports)
    {
        if (hasActiveHolders)
            throw new DomainRuleViolationException("position.has_holders", "End the position's assignments first.");
        if (hasActiveReports)
            throw new DomainRuleViolationException("position.has_reports", "Positions still report to this one; re-point them first.");

        IsActive = false;
    }

    private static void EnsureReportsToIsUsable(Position? reportsTo)
    {
        if (reportsTo is { IsActive: false })
            throw new DomainRuleViolationException("position.manager_inactive", "A position can't report to an inactive position.");
    }
}
