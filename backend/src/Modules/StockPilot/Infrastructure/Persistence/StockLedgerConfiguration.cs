using ForgeSuite.Modules.StockPilot.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;

internal sealed class InventoryBalanceConfiguration : IEntityTypeConfiguration<InventoryBalance>
{
    public void Configure(EntityTypeBuilder<InventoryBalance> balance)
    {
        // The checks are the last line of defence (ADR-015): even a bug in the guarded updates can't store negative
        // stock or reserve more than is on hand.
        balance.ToTable("InventoryBalances", table =>
        {
            table.HasCheckConstraint("CK_InventoryBalances_OnHand", "[QuantityOnHand] >= 0");
            table.HasCheckConstraint("CK_InventoryBalances_Reserved", "[QuantityReserved] >= 0 AND [QuantityReserved] <= [QuantityOnHand]");
        });
        balance.Property(x => x.Id).ValueGeneratedNever();
        balance.Property(x => x.QuantityOnHand).HasPrecision(Product.QuantityPrecision, Product.QuantityScale);
        balance.Property(x => x.QuantityReserved).HasPrecision(Product.QuantityPrecision, Product.QuantityScale);
        balance.Ignore(x => x.QuantityAvailable);
        balance.HasIndex(x => new { x.ProductId, x.WarehouseId }).IsUnique(); // one balance per product per warehouse
        balance.HasIndex(x => x.WarehouseId);
        balance.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        balance.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> movement)
    {
        movement.ToTable("StockMovements", table =>
        {
            table.HasCheckConstraint("CK_StockMovements_Quantity", "[Quantity] > 0"); // the type gives the direction
            table.HasCheckConstraint("CK_StockMovements_After", "[OnHandAfter] >= 0 AND [ReservedAfter] >= 0");
            // Transfer halves always point at their transfer, and nothing else does (P2-4).
            table.HasCheckConstraint("CK_StockMovements_Transfer",
                "([Type] IN (N'TransferOut', N'TransferIn') AND [TransferId] IS NOT NULL) OR ([Type] NOT IN (N'TransferOut', N'TransferIn') AND [TransferId] IS NULL)");
        });
        movement.Property(x => x.Id).UseIdentityColumn();
        movement.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
        movement.Property(x => x.Quantity).HasPrecision(Product.QuantityPrecision, Product.QuantityScale);
        movement.Property(x => x.OnHandAfter).HasPrecision(Product.QuantityPrecision, Product.QuantityScale);
        movement.Property(x => x.ReservedAfter).HasPrecision(Product.QuantityPrecision, Product.QuantityScale);
        movement.Property(x => x.Reference).HasMaxLength(StockMovement.ReferenceMaxLength);
        movement.Property(x => x.Note).HasMaxLength(StockMovement.NoteMaxLength);

        // Movement history for one product in one warehouse, newest first.
        movement.HasIndex(x => new { x.ProductId, x.WarehouseId, x.OccurredAtUtc }).IsDescending(false, false, true);
        movement.HasIndex(x => x.WarehouseId);
        movement.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        movement.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        movement.HasOne<AdjustmentReason>().WithMany().HasForeignKey(x => x.AdjustmentReasonId).OnDelete(DeleteBehavior.Restrict);
        movement.HasOne<StockTransfer>().WithMany().HasForeignKey(x => x.TransferId).OnDelete(DeleteBehavior.Restrict);
        movement.HasIndex(x => x.TransferId).HasFilter("[TransferId] IS NOT NULL");
    }
}

internal sealed class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
{
    public void Configure(EntityTypeBuilder<StockTransfer> transfer)
    {
        transfer.ToTable("StockTransfers", table =>
        {
            table.HasCheckConstraint("CK_StockTransfers_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_StockTransfers_Warehouses", "[FromWarehouseId] <> [ToWarehouseId]");
        });
        transfer.Property(x => x.Id).ValueGeneratedNever();
        transfer.Property(x => x.Quantity).HasPrecision(Product.QuantityPrecision, Product.QuantityScale);
        transfer.Property(x => x.Reference).HasMaxLength(StockMovement.ReferenceMaxLength);
        transfer.Property(x => x.Note).HasMaxLength(StockMovement.NoteMaxLength);

        // Newest first for one product; either side for one warehouse.
        transfer.HasIndex(x => new { x.ProductId, x.OccurredAtUtc }).IsDescending(false, true);
        transfer.HasIndex(x => x.FromWarehouseId);
        transfer.HasIndex(x => x.ToWarehouseId);
        transfer.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        transfer.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.FromWarehouseId).OnDelete(DeleteBehavior.Restrict);
        transfer.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.ToWarehouseId).OnDelete(DeleteBehavior.Restrict);
    }
}
