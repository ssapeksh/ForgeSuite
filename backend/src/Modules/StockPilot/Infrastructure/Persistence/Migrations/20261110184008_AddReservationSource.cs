using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.StockPilot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReservationSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceId",
                schema: "stockpilot",
                table: "StockReservations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SourceLine",
                schema: "stockpilot",
                table: "StockReservations",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceType",
                schema: "stockpilot",
                table: "StockReservations",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_StockReservations_ActiveSource",
                schema: "stockpilot",
                table: "StockReservations",
                columns: new[] { "SourceType", "SourceId", "SourceLine" },
                unique: true,
                filter: "[Status] = N'Active' AND [SourceId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_StockReservations_Source",
                schema: "stockpilot",
                table: "StockReservations",
                sql: "([SourceType] IS NULL AND [SourceId] IS NULL AND [SourceLine] IS NULL) OR ([SourceType] IS NOT NULL AND [SourceId] IS NOT NULL AND [SourceLine] >= 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_StockReservations_ActiveSource",
                schema: "stockpilot",
                table: "StockReservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_StockReservations_Source",
                schema: "stockpilot",
                table: "StockReservations");

            migrationBuilder.DropColumn(
                name: "SourceId",
                schema: "stockpilot",
                table: "StockReservations");

            migrationBuilder.DropColumn(
                name: "SourceLine",
                schema: "stockpilot",
                table: "StockReservations");

            migrationBuilder.DropColumn(
                name: "SourceType",
                schema: "stockpilot",
                table: "StockReservations");
        }
    }
}
