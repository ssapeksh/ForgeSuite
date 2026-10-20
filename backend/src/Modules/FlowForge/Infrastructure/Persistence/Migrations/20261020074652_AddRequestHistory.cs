using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRequestHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Comment",
                schema: "flowforge",
                table: "RequestApprovalSteps",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Title",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(160)",
                oldMaxLength: 160);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmittedAtUtc",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RequestHistory",
                schema: "flowforge",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BusinessRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    FromStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    ToStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StepNumber = table.Column<int>(type: "int", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Details = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RequestHistory_BusinessRequests_BusinessRequestId",
                        column: x => x.BusinessRequestId,
                        principalSchema: "flowforge",
                        principalTable: "BusinessRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RequestHistory_BusinessRequestId_OccurredAtUtc",
                schema: "flowforge",
                table: "RequestHistory",
                columns: new[] { "BusinessRequestId", "OccurredAtUtc" });

            // Backfill only what the existing data proves (Slice D, decision 3a): who created each request and when,
            // and every decided step. Submit times were never stored, so no Submitted entries are invented.
            migrationBuilder.Sql("""
                INSERT INTO [flowforge].[RequestHistory]
                    ([BusinessRequestId], [Action], [FromStatus], [ToStatus], [StepNumber], [ActorId], [Comment], [Details], [OccurredAtUtc])
                SELECT r.[Id], 'Created', NULL, 'Draft', NULL, r.[CreatedBy], NULL, 'Backfilled by migration', r.[CreatedAtUtc]
                FROM [flowforge].[BusinessRequests] r;

                INSERT INTO [flowforge].[RequestHistory]
                    ([BusinessRequestId], [Action], [FromStatus], [ToStatus], [StepNumber], [ActorId], [Comment], [Details], [OccurredAtUtc])
                SELECT s.[BusinessRequestId],
                       CASE WHEN s.[Status] = 'Rejected' THEN 'Rejected'
                            WHEN r.[Status] = 'Approved' AND s.[StepNumber] = last.[LastStep] THEN 'Approved'
                            ELSE 'StepApproved' END,
                       'PendingApproval',
                       CASE WHEN s.[Status] = 'Rejected' THEN 'Rejected'
                            WHEN r.[Status] = 'Approved' AND s.[StepNumber] = last.[LastStep] THEN 'Approved'
                            ELSE 'PendingApproval' END,
                       s.[StepNumber], s.[DecidedBy], NULL, 'Backfilled by migration', s.[DecidedAtUtc]
                FROM [flowforge].[RequestApprovalSteps] s
                JOIN [flowforge].[BusinessRequests] r ON r.[Id] = s.[BusinessRequestId]
                CROSS APPLY (SELECT MAX(x.[StepNumber]) AS [LastStep]
                             FROM [flowforge].[RequestApprovalSteps] x
                             WHERE x.[BusinessRequestId] = s.[BusinessRequestId]) last
                WHERE s.[Status] IN ('Approved', 'Rejected') AND s.[DecidedBy] IS NOT NULL AND s.[DecidedAtUtc] IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RequestHistory",
                schema: "flowforge");

            migrationBuilder.DropColumn(
                name: "Comment",
                schema: "flowforge",
                table: "RequestApprovalSteps");

            migrationBuilder.DropColumn(
                name: "SubmittedAtUtc",
                schema: "flowforge",
                table: "BusinessRequests");

            // Shrinking back to 160 fails (rather than truncating) if any title is longer: rolling back must not lose data.
            migrationBuilder.AlterColumn<string>(
                name: "Title",
                schema: "flowforge",
                table: "BusinessRequests",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);
        }
    }
}
