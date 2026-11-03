using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "incidenthub");

            migrationBuilder.CreateSequence(
                name: "IncidentNumbers",
                schema: "incidenthub",
                startValue: 1001L);

            migrationBuilder.CreateTable(
                name: "EscalationLevels",
                schema: "incidenthub",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Stage = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    TriggerPercent = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EscalationLevels", x => x.Id);
                    table.CheckConstraint("CK_EscalationLevels_TriggerPercent", "[TriggerPercent] > 0");
                });

            migrationBuilder.CreateTable(
                name: "IncidentCategories",
                schema: "incidenthub",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentCategories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SlaPolicies",
                schema: "incidenthub",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Priority = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: true),
                    ResponseTargetMinutes = table.Column<int>(type: "int", nullable: false),
                    ResolutionTargetMinutes = table.Column<int>(type: "int", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    EffectiveFromUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SlaPolicies", x => x.Id);
                    table.CheckConstraint("CK_SlaPolicies_Resolution", "[ResolutionTargetMinutes] >= [ResponseTargetMinutes]");
                    table.CheckConstraint("CK_SlaPolicies_Response", "[ResponseTargetMinutes] > 0");
                    table.ForeignKey(
                        name: "FK_SlaPolicies_IncidentCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalSchema: "incidenthub",
                        principalTable: "IncidentCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Incidents",
                schema: "incidenthub",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IncidentNumber = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "NEXT VALUE FOR [incidenthub].[IncidentNumbers]"),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    Priority = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ReportedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssigneeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SlaPolicyId = table.Column<int>(type: "int", nullable: true),
                    ResponseDueAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResolutionDueAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FirstRespondedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResolvedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SourceModule = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    SourceReference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Incidents", x => x.Id);
                    table.CheckConstraint("CK_Incidents_Deadlines", "([ResponseDueAtUtc] IS NULL AND [ResolutionDueAtUtc] IS NULL) OR ([ResponseDueAtUtc] IS NOT NULL AND [ResolutionDueAtUtc] IS NOT NULL AND [ResolutionDueAtUtc] >= [ResponseDueAtUtc])");
                    table.ForeignKey(
                        name: "FK_Incidents_IncidentCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalSchema: "incidenthub",
                        principalTable: "IncidentCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Incidents_SlaPolicies_SlaPolicyId",
                        column: x => x.SlaPolicyId,
                        principalSchema: "incidenthub",
                        principalTable: "SlaPolicies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IncidentStatusHistory",
                schema: "incidenthub",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromStatus = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    ToStatus = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentStatusHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IncidentStatusHistory_Incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalSchema: "incidenthub",
                        principalTable: "Incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "incidenthub",
                table: "EscalationLevels",
                columns: new[] { "Id", "IsActive", "Name", "Stage", "TriggerPercent" },
                values: new object[,]
                {
                    { 1, true, "Warning", 1, 80 },
                    { 2, true, "Breached", 2, 100 },
                    { 3, true, "Critical", 3, 150 }
                });

            migrationBuilder.InsertData(
                schema: "incidenthub",
                table: "IncidentCategories",
                columns: new[] { "Id", "Code", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, "APP", true, "Application" },
                    { 2, "INFRA", true, "Infrastructure" },
                    { 3, "INV", true, "Inventory" },
                    { 4, "SEC", true, "Security" }
                });

            migrationBuilder.InsertData(
                schema: "incidenthub",
                table: "SlaPolicies",
                columns: new[] { "Id", "CategoryId", "EffectiveFromUtc", "IsEnabled", "Priority", "ResolutionTargetMinutes", "ResponseTargetMinutes" },
                values: new object[,]
                {
                    { 1, null, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "P1Critical", 240, 15 },
                    { 2, null, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "P2High", 480, 30 },
                    { 3, null, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "P3Medium", 4320, 240 },
                    { 4, null, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "P4Low", 7200, 1440 },
                    { 5, 4, new DateTimeOffset(new DateTime(2026, 11, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "P2High", 240, 15 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_EscalationLevels_Stage",
                schema: "incidenthub",
                table: "EscalationLevels",
                column: "Stage",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IncidentCategories_Code",
                schema: "incidenthub",
                table: "IncidentCategories",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_AssigneeId",
                schema: "incidenthub",
                table: "Incidents",
                column: "AssigneeId",
                filter: "[AssigneeId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_CategoryId",
                schema: "incidenthub",
                table: "Incidents",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_IncidentNumber",
                schema: "incidenthub",
                table: "Incidents",
                column: "IncidentNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_ReportedBy_CreatedAtUtc",
                schema: "incidenthub",
                table: "Incidents",
                columns: new[] { "ReportedBy", "CreatedAtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_SlaPolicyId",
                schema: "incidenthub",
                table: "Incidents",
                column: "SlaPolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_Status_ResolutionDueAtUtc",
                schema: "incidenthub",
                table: "Incidents",
                columns: new[] { "Status", "ResolutionDueAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentStatusHistory_IncidentId_OccurredAtUtc",
                schema: "incidenthub",
                table: "IncidentStatusHistory",
                columns: new[] { "IncidentId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SlaPolicies_CategoryId",
                schema: "incidenthub",
                table: "SlaPolicies",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_SlaPolicies_Priority_CategoryId",
                schema: "incidenthub",
                table: "SlaPolicies",
                columns: new[] { "Priority", "CategoryId" },
                unique: true,
                filter: "[IsEnabled] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EscalationLevels",
                schema: "incidenthub");

            migrationBuilder.DropTable(
                name: "IncidentStatusHistory",
                schema: "incidenthub");

            migrationBuilder.DropTable(
                name: "Incidents",
                schema: "incidenthub");

            migrationBuilder.DropTable(
                name: "SlaPolicies",
                schema: "incidenthub");

            migrationBuilder.DropTable(
                name: "IncidentCategories",
                schema: "incidenthub");

            migrationBuilder.DropSequence(
                name: "IncidentNumbers",
                schema: "incidenthub");
        }
    }
}
