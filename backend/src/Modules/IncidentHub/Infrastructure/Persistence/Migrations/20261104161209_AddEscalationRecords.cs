using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEscalationRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EscalationRecords",
                schema: "incidenthub",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TargetType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    EscalationLevelId = table.Column<int>(type: "int", nullable: false),
                    Stage = table.Column<int>(type: "int", nullable: false),
                    DueAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EscalatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TriggeredBy = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TargetPositionId = table.Column<int>(type: "int", nullable: true),
                    Action = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EscalationRecords", x => x.Id);
                    table.CheckConstraint("CK_EscalationRecords_Actor", "([TriggeredBy] = N'System' AND [ActorId] IS NULL) OR ([TriggeredBy] = N'Manual' AND [ActorId] IS NOT NULL)");
                    table.CheckConstraint("CK_EscalationRecords_Stage", "[Stage] > 0");
                    table.ForeignKey(
                        name: "FK_EscalationRecords_EscalationLevels_EscalationLevelId",
                        column: x => x.EscalationLevelId,
                        principalSchema: "incidenthub",
                        principalTable: "EscalationLevels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EscalationRecords_Incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalSchema: "incidenthub",
                        principalTable: "Incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EscalationRecords_EscalationLevelId",
                schema: "incidenthub",
                table: "EscalationRecords",
                column: "EscalationLevelId");

            migrationBuilder.CreateIndex(
                name: "IX_EscalationRecords_IncidentId_TargetType_Stage",
                schema: "incidenthub",
                table: "EscalationRecords",
                columns: new[] { "IncidentId", "TargetType", "Stage" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EscalationRecords_TargetPositionId",
                schema: "incidenthub",
                table: "EscalationRecords",
                column: "TargetPositionId",
                filter: "[TargetPositionId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EscalationRecords",
                schema: "incidenthub");
        }
    }
}
