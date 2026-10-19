using ForgeSuite.BuildingBlocks.Domain;
using ForgeSuite.Modules.Core.Domain;

namespace ForgeSuite.Modules.Core.Application;

public sealed record AssignPositionCommand(Guid UserId, int PositionId, bool MakePrimary);

public sealed class AssignPosition(IOrganizationStore store, TimeProvider clock)
{
    public async Task<PositionAssignment> HandleAsync(AssignPositionCommand command, CancellationToken cancellationToken)
    {
        _ = await store.FindUserAsync(command.UserId, cancellationToken)
            ?? throw new DomainNotFoundException("user.not_found", $"User {command.UserId} doesn't exist.");
        var position = await store.RequirePositionAsync(command.PositionId, cancellationToken);
        var assignments = await store.GetUserAssignmentsAsync(command.UserId, cancellationToken);

        var (added, _) = assignments.Assign(position, command.MakePrimary, clock);
        store.Add(added);
        await store.SaveChangesAsync(cancellationToken);
        return added;
    }
}

public sealed record EndAssignmentCommand(int AssignmentId, int? NewPrimaryAssignmentId);

public sealed class EndAssignment(IOrganizationStore store, TimeProvider clock)
{
    public async Task<PositionAssignment> HandleAsync(EndAssignmentCommand command, CancellationToken cancellationToken)
    {
        var target = await store.RequireActiveAssignmentAsync(command.AssignmentId, cancellationToken);
        var assignments = await store.GetUserAssignmentsAsync(target.UserId, cancellationToken);

        // The API speaks assignment IDs; within one user the domain identifies assignments by position.
        int? newPrimaryPositionId = command.NewPrimaryAssignmentId is { } newPrimaryId
            ? (assignments.Active.SingleOrDefault(a => a.Id == newPrimaryId)
               ?? throw new DomainRuleViolationException("assignment.primary_invalid",
                   "The new primary must be another active assignment of the same user.")).PositionId
            : null;

        var (ended, _) = assignments.End(target.PositionId, newPrimaryPositionId, clock);
        await store.SaveChangesAsync(cancellationToken);
        return ended;
    }
}

public sealed class MakeAssignmentPrimary(IOrganizationStore store)
{
    public async Task<PositionAssignment> HandleAsync(int assignmentId, CancellationToken cancellationToken)
    {
        var target = await store.RequireActiveAssignmentAsync(assignmentId, cancellationToken);
        var assignments = await store.GetUserAssignmentsAsync(target.UserId, cancellationToken);

        assignments.MakePrimary(target.PositionId);
        await store.SaveChangesAsync(cancellationToken);
        return assignments.Active.Single(a => a.PositionId == target.PositionId);
    }
}

internal static class AssignmentStoreExtensions
{
    public static async Task<PositionAssignment> RequireActiveAssignmentAsync(this IOrganizationStore store, int id, CancellationToken cancellationToken)
    {
        var assignment = await store.FindAssignmentAsync(id, cancellationToken)
            ?? throw new DomainNotFoundException("assignment.not_found", $"Assignment {id} doesn't exist.");
        return assignment.IsActive
            ? assignment
            : throw new DomainRuleViolationException("assignment.ended", "That assignment has already ended.");
    }
}
