namespace ForgeSuite.Modules.FlowForge.Domain;

/// <summary>Kind of business request (DB design M4). Reference data, identical in every environment.</summary>
public sealed class RequestType
{
    public const int GeneralId = 1;
    public const string GeneralCode = "GENERAL";

    private RequestType()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    internal RequestType(int id, string code, string name, bool requiresStock)
    {
        Id = id;
        Code = code;
        Name = name;
        RequiresStock = requiresStock;
        IsActive = true;
    }

    public int Id { get; private set; }
    public string Code { get; private set; }
    public string Name { get; private set; }

    /// <summary>Approving it should reserve stock (cross-module scenario, Phase 5).</summary>
    public bool RequiresStock { get; private set; }

    public bool IsActive { get; private set; }

    internal static IReadOnlyList<RequestType> Seed { get; } =
    [
        new(GeneralId, GeneralCode, "General", requiresStock: false),
        new(2, "PURCHASE", "Purchase", requiresStock: false),
        new(3, "STOCK", "Stock request", requiresStock: true),
        new(4, "ACCESS", "Access request", requiresStock: false),
    ];
}
