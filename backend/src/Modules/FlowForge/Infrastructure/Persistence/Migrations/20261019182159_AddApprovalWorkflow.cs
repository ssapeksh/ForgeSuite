using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApprovalWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Amount",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovalFlowKey",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DepartmentId",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Priority",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Normal");

            migrationBuilder.AddColumn<int>(
                name: "RaisedFromAssignmentId",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RequestTypeId",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "RequestApprovalSteps",
                schema: "flowforge",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BusinessRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StepNumber = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ApproverPositionId = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    DecidedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestApprovalSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RequestApprovalSteps_BusinessRequests_BusinessRequestId",
                        column: x => x.BusinessRequestId,
                        principalSchema: "flowforge",
                        principalTable: "BusinessRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RequestTypes",
                schema: "flowforge",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RequiresStock = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestTypes", x => x.Id);
                });

            migrationBuilder.InsertData(
                schema: "flowforge",
                table: "RequestTypes",
                columns: new[] { "Id", "Code", "IsActive", "Name", "RequiresStock" },
                values: new object[,]
                {
                    { 1, "GENERAL", true, "General", false },
                    { 2, "PURCHASE", true, "Purchase", false },
                    { 3, "STOCK", true, "Stock request", true },
                    { 4, "ACCESS", true, "Access request", false }
                });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessRequests_CreatedBy",
                schema: "flowforge",
                table: "BusinessRequests",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessRequests_RequestTypeId",
                schema: "flowforge",
                table: "BusinessRequests",
                column: "RequestTypeId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BusinessRequests_Amount",
                schema: "flowforge",
                table: "BusinessRequests",
                sql: "[Amount] IS NULL OR [Amount] >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_RequestApprovalSteps_ApproverPositionId_Status",
                schema: "flowforge",
                table: "RequestApprovalSteps",
                columns: new[] { "ApproverPositionId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_RequestApprovalSteps_BusinessRequestId_StepNumber",
                schema: "flowforge",
                table: "RequestApprovalSteps",
                columns: new[] { "BusinessRequestId", "StepNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RequestTypes_Code",
                schema: "flowforge",
                table: "RequestTypes",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessRequests_RequestTypes_RequestTypeId",
                schema: "flowforge",
                table: "BusinessRequests",
                column: "RequestTypeId",
                principalSchema: "flowforge",
                principalTable: "RequestTypes",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BusinessRequests_RequestTypes_RequestTypeId",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropTable(
                name: "RequestApprovalSteps",
                schema: "flowforge");

            migrationBuilder.DropTable(
                name: "RequestTypes",
                schema: "flowforge");

            migrationBuilder.DropIndex(
                name: "IX_BusinessRequests_CreatedBy",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropIndex(
                name: "IX_BusinessRequests_RequestTypeId",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BusinessRequests_Amount",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropColumn(
                name: "Amount",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropColumn(
                name: "ApprovalFlowKey",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropColumn(
                name: "DepartmentId",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropColumn(
                name: "Priority",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropColumn(
                name: "RaisedFromAssignmentId",
                schema: "flowforge",
                table: "BusinessRequests");

            migrationBuilder.DropColumn(
                name: "RequestTypeId",
                schema: "flowforge",
                table: "BusinessRequests");
        }
    }
}
