using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.Core.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssignmentAuditColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // P6-4a: who assigned each position and who changed the assignment last (IAuditable). Rows that already
            // exist get Guid.Empty (AuditActor.System): honestly "unknown", nobody recorded it at the time.

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                schema: "core",
                table: "PositionAssignments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedBy",
                schema: "core",
                table: "PositionAssignments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedBy",
                schema: "core",
                table: "PositionAssignments");

            migrationBuilder.DropColumn(
                name: "UpdatedBy",
                schema: "core",
                table: "PositionAssignments");
        }
    }
}
