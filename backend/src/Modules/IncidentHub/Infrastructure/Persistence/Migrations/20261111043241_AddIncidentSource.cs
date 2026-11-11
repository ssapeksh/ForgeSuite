using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.IncidentHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "UX_Incidents_OpenSource",
                schema: "incidenthub",
                table: "Incidents",
                columns: new[] { "SourceModule", "SourceReference" },
                unique: true,
                filter: "[Status] <> N'Closed' AND [SourceReference] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Incidents_Source",
                schema: "incidenthub",
                table: "Incidents",
                sql: "([SourceModule] IS NULL AND [SourceReference] IS NULL) OR ([SourceModule] IS NOT NULL AND [SourceReference] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Incidents_OpenSource",
                schema: "incidenthub",
                table: "Incidents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Incidents_Source",
                schema: "incidenthub",
                table: "Incidents");
        }
    }
}
