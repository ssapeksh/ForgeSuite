using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalogAuditColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Gate 2: who created each product/warehouse and who changed it last (IAuditable). Rows that already exist
            // get Guid.Empty (AuditActor.System): honestly "unknown", nobody recorded it at the time.

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                schema: "stockpilot",
                table: "Warehouses",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedBy",
                schema: "stockpilot",
                table: "Warehouses",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                schema: "stockpilot",
                table: "Products",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedBy",
                schema: "stockpilot",
                table: "Products",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedBy",
                schema: "stockpilot",
                table: "Warehouses");

            migrationBuilder.DropColumn(
                name: "UpdatedBy",
                schema: "stockpilot",
                table: "Warehouses");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                schema: "stockpilot",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "UpdatedBy",
                schema: "stockpilot",
                table: "Products");
        }
    }
}
