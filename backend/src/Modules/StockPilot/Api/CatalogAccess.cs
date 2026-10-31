using ForgeSuite.BuildingBlocks.Identity;

namespace ForgeSuite.Modules.StockPilot.Api;

/// <summary>
/// Phase 2 decision 4a: Admins and inventory operators maintain the catalog; any active account can read it (requesters
/// will pick products for stock requests). Stock movements (P2-2) will be InventoryOperator only.
/// </summary>
internal static class CatalogAccess
{
    public const string Maintainers = $"{Roles.Admin},{Roles.InventoryOperator}";
}
