using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStockTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TransferId",
                schema: "stockpilot",
                table: "StockMovements",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StockTransfers",
                schema: "stockpilot",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromWarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ToWarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransfers", x => x.Id);
                    table.CheckConstraint("CK_StockTransfers_Quantity", "[Quantity] > 0");
                    table.CheckConstraint("CK_StockTransfers_Warehouses", "[FromWarehouseId] <> [ToWarehouseId]");
                    table.ForeignKey(
                        name: "FK_StockTransfers_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "stockpilot",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransfers_Warehouses_FromWarehouseId",
                        column: x => x.FromWarehouseId,
                        principalSchema: "stockpilot",
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransfers_Warehouses_ToWarehouseId",
                        column: x => x.ToWarehouseId,
                        principalSchema: "stockpilot",
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_TransferId",
                schema: "stockpilot",
                table: "StockMovements",
                column: "TransferId",
                filter: "[TransferId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockMovements_Transfer",
                schema: "stockpilot",
                table: "StockMovements",
                sql: "([Type] IN (N'TransferOut', N'TransferIn') AND [TransferId] IS NOT NULL) OR ([Type] NOT IN (N'TransferOut', N'TransferIn') AND [TransferId] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_FromWarehouseId",
                schema: "stockpilot",
                table: "StockTransfers",
                column: "FromWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_ProductId_OccurredAtUtc",
                schema: "stockpilot",
                table: "StockTransfers",
                columns: new[] { "ProductId", "OccurredAtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_ToWarehouseId",
                schema: "stockpilot",
                table: "StockTransfers",
                column: "ToWarehouseId");

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_StockTransfers_TransferId",
                schema: "stockpilot",
                table: "StockMovements",
                column: "TransferId",
                principalSchema: "stockpilot",
                principalTable: "StockTransfers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_StockTransfers_TransferId",
                schema: "stockpilot",
                table: "StockMovements");

            migrationBuilder.DropTable(
                name: "StockTransfers",
                schema: "stockpilot");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_TransferId",
                schema: "stockpilot",
                table: "StockMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockMovements_Transfer",
                schema: "stockpilot",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "TransferId",
                schema: "stockpilot",
                table: "StockMovements");
        }
    }
}
