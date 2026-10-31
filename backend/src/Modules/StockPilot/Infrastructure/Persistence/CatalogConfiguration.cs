using ForgeSuite.BuildingBlocks.Persistence;
using ForgeSuite.Modules.StockPilot.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;

// Reference data lives in the migration (HasData): every environment needs the same rows with the same ids.

internal sealed class UnitOfMeasureConfiguration : IEntityTypeConfiguration<UnitOfMeasure>
{
    public void Configure(EntityTypeBuilder<UnitOfMeasure> unit)
    {
        unit.ToTable("UnitsOfMeasure");
        unit.Property(x => x.Id).ValueGeneratedNever();
        unit.Property(x => x.Code).HasMaxLength(16);
        unit.Property(x => x.Name).HasMaxLength(100);
        unit.HasIndex(x => x.Code).IsUnique();
        unit.HasData(UnitOfMeasure.Seed.Select(u => new { u.Id, u.Code, u.Name, u.AllowsFractions, u.IsActive }));
    }
}

internal sealed class ProductCategoryConfiguration : IEntityTypeConfiguration<ProductCategory>
{
    public void Configure(EntityTypeBuilder<ProductCategory> category)
    {
        category.ToTable("ProductCategories");
        category.Property(x => x.Id).ValueGeneratedNever();
        category.Property(x => x.Code).HasMaxLength(32);
        category.Property(x => x.Name).HasMaxLength(100);
        category.HasIndex(x => x.Code).IsUnique();
        category.HasData(ProductCategory.Seed.Select(c => new { c.Id, c.Code, c.Name, c.IsActive }));
    }
}

internal sealed class AdjustmentReasonConfiguration : IEntityTypeConfiguration<AdjustmentReason>
{
    public void Configure(EntityTypeBuilder<AdjustmentReason> reason)
    {
        reason.ToTable("AdjustmentReasons");
        reason.Property(x => x.Id).ValueGeneratedNever();
        reason.Property(x => x.Code).HasMaxLength(32);
        reason.Property(x => x.Name).HasMaxLength(100);
        reason.HasIndex(x => x.Code).IsUnique();
        reason.HasData(AdjustmentReason.Seed.Select(r => new { r.Id, r.Code, r.Name, r.IsActive }));
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> product)
    {
        product.ToTable("Products", table => table.HasCheckConstraint("CK_Products_ReorderThreshold", "[ReorderThreshold] >= 0"));
        product.HasRowVersion();
        product.Property(x => x.Id).ValueGeneratedNever();
        product.Property(x => x.Sku).HasMaxLength(Product.SkuMaxLength);
        product.Property(x => x.Name).HasMaxLength(Product.NameMaxLength);
        product.Property(x => x.Description).HasMaxLength(Product.DescriptionMaxLength);
        product.Property(x => x.ReorderThreshold).HasPrecision(Product.QuantityPrecision, Product.QuantityScale);

        // The unique index is the real guard against duplicate SKUs (two creates racing); the use case only asks first.
        product.HasIndex(x => x.Sku).IsUnique();
        product.HasIndex(x => x.Name);
        product.HasOne<ProductCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        product.HasOne<UnitOfMeasure>().WithMany().HasForeignKey(x => x.UnitOfMeasureId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> warehouse)
    {
        warehouse.ToTable("Warehouses");
        warehouse.HasRowVersion();
        warehouse.Property(x => x.Id).ValueGeneratedNever();
        warehouse.Property(x => x.Code).HasMaxLength(Warehouse.CodeMaxLength);
        warehouse.Property(x => x.Name).HasMaxLength(Warehouse.NameMaxLength);
        warehouse.Property(x => x.Location).HasMaxLength(Warehouse.LocationMaxLength);
        warehouse.HasIndex(x => x.Code).IsUnique();
    }
}
