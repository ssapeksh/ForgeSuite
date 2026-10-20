using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddConfigurableApprovalFlows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ApprovalFlowVersion",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "int",
                nullable: true);

            // B1 routed every submitted request with the code-defined default flow, which is version 1 of the seeded "default".
            migrationBuilder.Sql(
                "UPDATE [flowforge].[BusinessRequests] SET [ApprovalFlowVersion] = 1 WHERE [ApprovalFlowKey] IS NOT NULL;");

            migrationBuilder.CreateTable(
                name: "ApprovalFlowRules",
                schema: "flowforge",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    EvaluationOrder = table.Column<int>(type: "int", nullable: false),
                    FlowKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DepartmentId = table.Column<int>(type: "int", nullable: true),
                    RequestTypeId = table.Column<int>(type: "int", nullable: true),
                    MinAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    MaxAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Priority = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalFlowRules", x => x.Id);
                    table.CheckConstraint("CK_ApprovalFlowRules_AmountRange", "([MinAmount] IS NULL OR [MinAmount] >= 0) AND ([MaxAmount] IS NULL OR [MaxAmount] > 0) AND ([MinAmount] IS NULL OR [MaxAmount] IS NULL OR [MinAmount] < [MaxAmount])");
                    table.CheckConstraint("CK_ApprovalFlowRules_EvaluationOrder", "[EvaluationOrder] >= 1");
                    table.ForeignKey(
                        name: "FK_ApprovalFlowRules_RequestTypes_RequestTypeId",
                        column: x => x.RequestTypeId,
                        principalSchema: "flowforge",
                        principalTable: "RequestTypes",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ApprovalFlows",
                schema: "flowforge",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Key = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalFlows", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ApprovalFlowSteps",
                schema: "flowforge",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApprovalFlowId = table.Column<int>(type: "int", nullable: false),
                    StepNumber = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    LevelsUp = table.Column<int>(type: "int", nullable: true),
                    MinRank = table.Column<int>(type: "int", nullable: true),
                    PositionId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalFlowSteps", x => x.Id);
                    table.CheckConstraint("CK_ApprovalFlowSteps_KindParameters", "([Kind] = 'ReportingLine' AND [LevelsUp] IS NOT NULL AND [MinRank] IS NULL AND [PositionId] IS NULL) OR ([Kind] = 'UpToRank' AND [MinRank] IS NOT NULL AND [LevelsUp] IS NULL AND [PositionId] IS NULL) OR ([Kind] = 'FixedPosition' AND [PositionId] IS NOT NULL AND [LevelsUp] IS NULL AND [MinRank] IS NULL)");
                    table.ForeignKey(
                        name: "FK_ApprovalFlowSteps_ApprovalFlows_ApprovalFlowId",
                        column: x => x.ApprovalFlowId,
                        principalSchema: "flowforge",
                        principalTable: "ApprovalFlows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "flowforge",
                table: "ApprovalFlows",
                columns: new[] { "Id", "CreatedAtUtc", "IsActive", "IsCurrent", "Key", "Name", "Version" },
                values: new object[] { 1, new DateTimeOffset(new DateTime(2026, 10, 20, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, true, "default", "Default: manager approval", 1 });

            migrationBuilder.InsertData(
                schema: "flowforge",
                table: "ApprovalFlowSteps",
                columns: new[] { "Id", "ApprovalFlowId", "Kind", "LevelsUp", "MinRank", "Name", "PositionId", "StepNumber" },
                values: new object[] { 1, 1, "ReportingLine", 1, null, "Manager approval", null, 1 });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalFlowRules_EvaluationOrder",
                schema: "flowforge",
                table: "ApprovalFlowRules",
                column: "EvaluationOrder",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalFlowRules_FlowKey",
                schema: "flowforge",
                table: "ApprovalFlowRules",
                column: "FlowKey");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalFlowRules_RequestTypeId",
                schema: "flowforge",
                table: "ApprovalFlowRules",
                column: "RequestTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalFlows_Key_IsCurrent",
                schema: "flowforge",
                table: "ApprovalFlows",
                columns: new[] { "Key", "IsCurrent" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalFlows_Key_Version",
                schema: "flowforge",
                table: "ApprovalFlows",
                columns: new[] { "Key", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalFlowSteps_ApprovalFlowId_StepNumber",
                schema: "flowforge",
                table: "ApprovalFlowSteps",
                columns: new[] { "ApprovalFlowId", "StepNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApprovalFlowRules",
                schema: "flowforge");

            migrationBuilder.DropTable(
                name: "ApprovalFlowSteps",
                schema: "flowforge");

            migrationBuilder.DropTable(
                name: "ApprovalFlows",
                schema: "flowforge");

            migrationBuilder.DropColumn(
                name: "ApprovalFlowVersion",
                schema: "flowforge",
                table: "BusinessRequests");
        }
    }
}
