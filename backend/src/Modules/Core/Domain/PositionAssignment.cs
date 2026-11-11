using ForgeSuite.BuildingBlocks.Domain;

namespace ForgeSuite.Modules.Core.Domain;

/// <summary>A user holding a position. A user may hold several; exactly one active assignment is primary (ADR-009).</summary>
public sealed class PositionAssignment : IAuditable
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

    /// <summary>Who assigned it, and who changed it last (made it primary or not, ended it): filled when it's saved (IAuditable, P6-4a).</summary>
    public Guid CreatedBy { get; private set; }

    public Guid UpdatedBy { get; private set; }

    internal void SetPrimary(bool isPrimary) => IsPrimary = isPrimary;

    internal void End(TimeProvider clock)
    {
        EndsOnUtc = clock.GetUtcNow();
        IsPrimary = false;
    }
}
