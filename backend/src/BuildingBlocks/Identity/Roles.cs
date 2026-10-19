namespace ForgeSuite.BuildingBlocks.Identity;

/// <summary>Role names carried in the token's "role" claim (ADR-001). Roles are additive.</summary>
public static class Roles
{
    public const string Requester = "Requester";
    public const string Approver = "Approver";
    public const string InventoryOperator = "InventoryOperator";
    public const string SupportAgent = "SupportAgent";
    public const string Admin = "Admin";
}
