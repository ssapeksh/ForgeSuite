using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.Core.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Status replaces IsActive (ADR-012). Add it nullable, carry the old flag over, then make it required:
            // no default constraint is left behind, so a row inserted without a status fails instead of quietly
            // becoming Active.
            migrationBuilder.AddColumn<string>(
                name: "Status",
                schema: "core",
                table: "AppUsers",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE [core].[AppUsers] SET [Status] = CASE WHEN [IsActive] = 1 THEN N'Active' ELSE N'Deactivated' END;");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                schema: "core",
                table: "AppUsers",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(16)",
                oldMaxLength: 16,
                oldNullable: true);

            migrationBuilder.DropColumn(
                name: "IsActive",
                schema: "core",
                table: "AppUsers");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "StatusChangedAtUtc",
                schema: "core",
                table: "AppUsers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StatusChangedBy",
                schema: "core",
                table: "AppUsers",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StatusReason",
                schema: "core",
                table: "AppUsers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StatusVersion",
                schema: "core",
                table: "AppUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_Status",
                schema: "core",
                table: "AppUsers",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AppUsers_Status",
                schema: "core",
                table: "AppUsers");

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                schema: "core",
                table: "AppUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(
                "UPDATE [core].[AppUsers] SET [IsActive] = CASE WHEN [Status] = N'Active' THEN 1 ELSE 0 END;");

            migrationBuilder.DropColumn(
                name: "Status",
                schema: "core",
                table: "AppUsers");

            migrationBuilder.DropColumn(
                name: "StatusChangedAtUtc",
                schema: "core",
                table: "AppUsers");

            migrationBuilder.DropColumn(
                name: "StatusChangedBy",
                schema: "core",
                table: "AppUsers");

            migrationBuilder.DropColumn(
                name: "StatusReason",
                schema: "core",
                table: "AppUsers");

            migrationBuilder.DropColumn(
                name: "StatusVersion",
                schema: "core",
                table: "AppUsers");
        }
    }
}
