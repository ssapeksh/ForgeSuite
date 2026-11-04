using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IncidentAssignmentHistory",
                schema: "incidenthub",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreviousAssigneeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    NewAssigneeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentAssignmentHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IncidentAssignmentHistory_Incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalSchema: "incidenthub",
                        principalTable: "Incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IncidentComments",
                schema: "incidenthub",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentComments", x => x.Id);
                    table.CheckConstraint("CK_IncidentComments_Body", "LEN([Body]) > 0");
                    table.ForeignKey(
                        name: "FK_IncidentComments_Incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalSchema: "incidenthub",
                        principalTable: "Incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentAssignmentHistory_IncidentId_OccurredAtUtc",
                schema: "incidenthub",
                table: "IncidentAssignmentHistory",
                columns: new[] { "IncidentId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentComments_IncidentId_CreatedAtUtc",
                schema: "incidenthub",
                table: "IncidentComments",
                columns: new[] { "IncidentId", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IncidentAssignmentHistory",
                schema: "incidenthub");

            migrationBuilder.DropTable(
                name: "IncidentComments",
                schema: "incidenthub");
        }
    }
}
