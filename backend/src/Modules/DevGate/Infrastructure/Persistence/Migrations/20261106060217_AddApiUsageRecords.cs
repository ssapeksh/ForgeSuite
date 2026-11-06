using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.DevGate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApiUsageRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApiUsageRecords",
                schema: "devgate",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApiClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApiCredentialId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    HttpMethod = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    RouteTemplate = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    StatusCode = table.Column<int>(type: "int", nullable: false),
                    DurationMs = table.Column<int>(type: "int", nullable: false),
                    Units = table.Column<int>(type: "int", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiUsageRecords", x => x.Id);
                    table.CheckConstraint("CK_ApiUsageRecords_Counts", "[DurationMs] >= 0 AND [Units] >= 0");
                    table.CheckConstraint("CK_ApiUsageRecords_StatusCode", "[StatusCode] BETWEEN 100 AND 599");
                    table.ForeignKey(
                        name: "FK_ApiUsageRecords_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalSchema: "devgate",
                        principalTable: "ApiClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApiUsageRecords_ApiCredentials_ApiCredentialId",
                        column: x => x.ApiCredentialId,
                        principalSchema: "devgate",
                        principalTable: "ApiCredentials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApiUsageRecords_ApiClientId_OccurredAtUtc",
                schema: "devgate",
                table: "ApiUsageRecords",
                columns: new[] { "ApiClientId", "OccurredAtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_ApiUsageRecords_ApiCredentialId",
                schema: "devgate",
                table: "ApiUsageRecords",
                column: "ApiCredentialId");

            migrationBuilder.CreateIndex(
                name: "IX_ApiUsageRecords_OccurredAtUtc",
                schema: "devgate",
                table: "ApiUsageRecords",
                column: "OccurredAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApiUsageRecords",
                schema: "devgate");
        }
    }
}
