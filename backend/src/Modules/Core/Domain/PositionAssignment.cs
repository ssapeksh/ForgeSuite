namespace ForgeSuite.Modules.Core.Domain;

/// <summary>A user holding a position. A user may hold several; exactly one active assignment is primary (ADR-009).</summary>
public sealed class PositionAssignment
{
    private PositionAssignment()
    {
    }

    internal PositionAssignment(Guid userId, int positionId, bool isPrimary, TimeProvider clock)
    {
        UserId = userId;
        PositionId = positionId;
        IsPrimary = isPrimary;
        StartsOnUtc = clock.GetUtcNow();
    }

    public int Id { get; private set; }
    public Guid UserId { get; private set; }
    public int PositionId { get; private set; }
    public bool IsPrimary { get; private set; }
    public DateTimeOffset StartsOnUtc { get; private set; }

    /// <summary>Null while the assignment is active.</summary>
    public DateTimeOffset? EndsOnUtc { get; private set; }

    public bool IsActive => EndsOnUtc is null;

    internal void SetPrimary(bool isPrimary) => IsPrimary = isPrimary;

    internal void End(TimeProvider clock)
    {
        EndsOnUtc = clock.GetUtcNow();
        IsPrimary = false;
    }
}
