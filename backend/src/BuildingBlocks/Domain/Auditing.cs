namespace ForgeSuite.BuildingBlocks.Domain;

/// <summary>
/// An entity that records who created it and who changed it last (DB design: audit columns). The domain keeps its
/// own timestamps; the persistence layer's auditing interceptor fills these two on every save, so no use case can
/// forget them. Last change only: an entity that needs its full story keeps a history table (FlowForge's
/// RequestHistory, StockPilot's movement ledger).
/// </summary>
public interface IAuditable
{
    Guid CreatedBy { get; }
    Guid UpdatedBy { get; }
}

public static class AuditActor
{
    /// <summary>Not a person: the demo seeders, and rows that existed before their audit columns did (Gate 2).</summary>
    public static readonly Guid System = Guid.Empty;
}
