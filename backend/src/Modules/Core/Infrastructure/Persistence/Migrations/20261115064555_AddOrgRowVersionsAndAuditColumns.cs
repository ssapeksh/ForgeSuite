using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.Core.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrgRowVersionsAndAuditColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // P6-4b: departments and positions become optimistic (a rowversion, filled by SQL Server for every row,
            // existing ones included) and record who created and last changed them (IAuditable). Existing rows get
            // Guid.Empty (AuditActor.System): honestly "unknown", nobody recorded it at the time.

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                schema: "core",
                table: "Positions",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "core",
                table: "Positions",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedBy",
                schema: "core",
                table: "Positions",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                schema: "core",
                table: "Departments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "core",
                table: "Departments",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedBy",
                schema: "core",
                table: "Departments",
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
                table: "Positions");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "core",
                table: "Positions");

            migrationBuilder.DropColumn(
                name: "UpdatedBy",
                schema: "core",
                table: "Positions");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                schema: "core",
                table: "Departments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "core",
                table: "Departments");

            migrationBuilder.DropColumn(
                name: "UpdatedBy",
                schema: "core",
                table: "Departments");
        }
    }
}
