using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRowVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "flowforge",
                table: "ApprovalFlows",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "flowforge",
                table: "ApprovalFlowRules",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "flowforge",
                table: "ApprovalFlows");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "flowforge",
                table: "ApprovalFlowRules");
        }
    }
}
