using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStepDecidedByIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_RequestApprovalSteps_DecidedBy",
                schema: "flowforge",
                table: "RequestApprovalSteps",
                column: "DecidedBy",
                filter: "[DecidedBy] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RequestApprovalSteps_DecidedBy",
                schema: "flowforge",
                table: "RequestApprovalSteps");
        }
    }
}
