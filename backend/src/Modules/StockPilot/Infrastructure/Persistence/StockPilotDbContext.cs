using ForgeSuite.BuildingBlocks.Idempotency;
using ForgeSuite.Modules.StockPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence;

public sealed class StockPilotDbContext(DbContextOptions<StockPilotDbContext> options) : DbContext(options)
{
    public const string Schema = StockPilotModule.Schema;

    public DbSet<UnitOfMeasure> UnitsOfMeasure => Set<UnitOfMeasure>();
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<AdjustmentReason> AdjustmentReasons => Set<AdjustmentReason>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<InventoryBalance> InventoryBalances => Set<InventoryBalance>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(StockPilotDbContext).Assembly);
        modelBuilder.AddIdempotencyRecords(); // stock commands need an Idempotency-Key (ADR-005)
    }
}
