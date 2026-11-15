using ForgeSuite.BuildingBlocks.Identity;

namespace ForgeSuite.Modules.StockPilot.Api;

/// <summary>
/// Phase 2 decision 4a: Admins and inventory operators maintain the catalog; any active account can read it (requesters
/// will pick products for stock requests).
/// </summary>
internal static class CatalogAccess
{
    public const string Maintainers = $"{Roles.Admin},{Roles.InventoryOperator}";

    /// <summary>
    /// Who records stock (receipts, issues, adjustments, transfers, reservations). Inventory operators since P2-2, and
    /// admins since 2026-11-15: Admin holds every role's permissions, listed explicitly on each gate (ADR-001 amendment).
    /// </summary>
    public const string StockKeepers = $"{Roles.Admin},{Roles.InventoryOperator}";
}
