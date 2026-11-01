using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStockReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ReservationId",
                schema: "stockpilot",
                table: "StockMovements",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StockReservations",
                schema: "stockpilot",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockReservations", x => x.Id);
                    table.CheckConstraint("CK_StockReservations_Closed", "([Status] = N'Active' AND [ClosedAtUtc] IS NULL AND [ClosedById] IS NULL) OR ([Status] <> N'Active' AND [ClosedAtUtc] IS NOT NULL AND [ClosedById] IS NOT NULL)");
                    table.CheckConstraint("CK_StockReservations_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_StockReservations_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "stockpilot",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockReservations_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalSchema: "stockpilot",
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ReservationId",
                schema: "stockpilot",
                table: "StockMovements",
                column: "ReservationId",
                filter: "[ReservationId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockMovements_Reservation",
                schema: "stockpilot",
                table: "StockMovements",
                sql: "([Type] IN (N'Reserve', N'Release', N'Consume', N'Expire') AND [ReservationId] IS NOT NULL) OR ([Type] NOT IN (N'Reserve', N'Release', N'Consume', N'Expire') AND [ReservationId] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_StockReservations_ExpiresAtUtc",
                schema: "stockpilot",
                table: "StockReservations",
                column: "ExpiresAtUtc",
                filter: "[Status] = N'Active' AND [ExpiresAtUtc] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockReservations_ProductId_CreatedAtUtc",
                schema: "stockpilot",
                table: "StockReservations",
                columns: new[] { "ProductId", "CreatedAtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_StockReservations_WarehouseId",
                schema: "stockpilot",
                table: "StockReservations",
                column: "WarehouseId");

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_StockReservations_ReservationId",
                schema: "stockpilot",
                table: "StockMovements",
                column: "ReservationId",
                principalSchema: "stockpilot",
                principalTable: "StockReservations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_StockReservations_ReservationId",
                schema: "stockpilot",
                table: "StockMovements");

            migrationBuilder.DropTable(
                name: "StockReservations",
                schema: "stockpilot");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_ReservationId",
                schema: "stockpilot",
                table: "StockMovements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockMovements_Reservation",
                schema: "stockpilot",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "ReservationId",
                schema: "stockpilot",
                table: "StockMovements");
        }
    }
}
