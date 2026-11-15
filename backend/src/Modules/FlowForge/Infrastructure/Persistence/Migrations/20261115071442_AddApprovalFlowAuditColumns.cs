using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApprovalFlowAuditColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // P6-5a: who saved each flow version (and changed it last) and who created and last changed each rule
            // (IAuditable). Existing rows, the seeded default flow included, get Guid.Empty (AuditActor.System).

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                schema: "flowforge",
                table: "ApprovalFlows",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedBy",
                schema: "flowforge",
                table: "ApprovalFlows",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                schema: "flowforge",
                table: "ApprovalFlowRules",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "UpdatedBy",
                schema: "flowforge",
                table: "ApprovalFlowRules",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.UpdateData(
                schema: "flowforge",
                table: "ApprovalFlows",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "CreatedBy", "UpdatedBy" },
                values: new object[] { new Guid("00000000-0000-0000-0000-000000000000"), new Guid("00000000-0000-0000-0000-000000000000") });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedBy",
                schema: "flowforge",
                table: "ApprovalFlows");

            migrationBuilder.DropColumn(
                name: "UpdatedBy",
                schema: "flowforge",
                table: "ApprovalFlows");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                schema: "flowforge",
                table: "ApprovalFlowRules");

            migrationBuilder.DropColumn(
                name: "UpdatedBy",
                schema: "flowforge",
                table: "ApprovalFlowRules");
        }
    }
}
