using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.Core.Domain;

/// <summary>
/// One user's active assignments, and the rules that span them: no duplicates, and exactly one
/// primary while any are active. Load all of a user's active assignments, then act through this class.
/// Within one user an active assignment is identified by its position (duplicates are not allowed).
/// </summary>
public sealed class UserAssignments(Guid userId, IReadOnlyList<PositionAssignment> active)
{
    public Guid UserId { get; } = userId;

    public IReadOnlyList<PositionAssignment> Active { get; } = active;

    public PositionAssignment? Primary => Active.SingleOrDefault(a => a.IsPrimary);

    /// <summary>
    /// Assigns the user to <paramref name="position"/>. The first assignment is always primary;
    /// with <paramref name="makePrimary"/> it replaces the current primary.
    /// Returns the new assignment and, if one was demoted, the previous primary.
    /// </summary>
    public (PositionAssignment Added, PositionAssignment? Demoted) Assign(Position position, bool makePrimary, TimeProvider clock)
    {
        if (!position.IsActive)
            throw new DomainRuleViolationException("assignment.position_inactive", "Users can't be assigned to an inactive position.");
        if (Active.Any(a => a.PositionId == position.Id))
            throw new DomainRuleViolationException("assignment.duplicate", "The user already holds this position.");

        var primary = Primary;
        var becomesPrimary = primary is null || makePrimary;
        if (becomesPrimary)
            primary?.SetPrimary(false);

        var added = new PositionAssignment(UserId, position.Id, becomesPrimary, clock);
        return (added, becomesPrimary ? primary : null);
    }

    /// <summary>
    /// Ends the assignment to <paramref name="positionId"/>. Ending the primary while others remain requires
    /// <paramref name="newPrimaryPositionId"/>, so the user is never left with active assignments and no primary.
    /// Returns the ended assignment and the promoted one, if any.
    /// </summary>
    public (PositionAssignment Ended, PositionAssignment? Promoted) End(int positionId, int? newPrimaryPositionId, TimeProvider clock)
    {
        var assignment = Find(positionId);
        var others = Active.Where(a => a.PositionId != positionId).ToList();

        PositionAssignment? promoted = null;
        if (assignment.IsPrimary && others.Count > 0)
        {
            if (newPrimaryPositionId is null)
                throw new DomainRuleViolationException("assignment.primary_required",
                    "This is the user's primary assignment; choose which remaining assignment becomes primary.");
            promoted = others.SingleOrDefault(a => a.PositionId == newPrimaryPositionId)
                ?? throw new DomainRuleViolationException("assignment.primary_invalid", "The new primary must be another active assignment of the same user.");
        }

        assignment.End(clock);
        promoted?.SetPrimary(true);
        return (assignment, promoted);
    }

    /// <summary>Makes the assignment to <paramref name="positionId"/> primary; returns the demoted previous primary.</summary>
    public PositionAssignment? MakePrimary(int positionId)
    {
        var assignment = Find(positionId);
        if (assignment.IsPrimary)
            return null;

        var previous = Primary;
        previous?.SetPrimary(false);
        assignment.SetPrimary(true);
        return previous;
    }

    private PositionAssignment Find(int positionId) =>
        Active.SingleOrDefault(a => a.PositionId == positionId)
        ?? throw new DomainNotFoundException("assignment.not_found", "The user has no active assignment to that position.");
}
