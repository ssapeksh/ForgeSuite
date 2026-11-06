using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ForgeSuite.Modules.DevGate.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "devgate");

            migrationBuilder.CreateTable(
                name: "ApiClients",
                schema: "devgate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    OwnerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContactEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiClients", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ApiScopes",
                schema: "devgate",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiScopes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RateLimitPolicies",
                schema: "devgate",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Algorithm = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    PermitLimit = table.Column<int>(type: "int", nullable: false),
                    WindowSeconds = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RateLimitPolicies", x => x.Id);
                    table.CheckConstraint("CK_RateLimitPolicies_Limits", "[PermitLimit] > 0 AND [WindowSeconds] > 0");
                });

            migrationBuilder.CreateTable(
                name: "AdminAuditRecords",
                schema: "devgate",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Action = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EntityId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ApiClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Details = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminAuditRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdminAuditRecords_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalSchema: "devgate",
                        principalTable: "ApiClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApiCredentials",
                schema: "devgate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApiClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeyId = table.Column<string>(type: "char(12)", unicode: false, fixedLength: true, maxLength: 12, nullable: false),
                    SecretHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    Hint = table.Column<string>(type: "char(4)", unicode: false, fixedLength: true, maxLength: 4, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevokedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RevokeReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ReplacedByCredentialId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LastUsedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiCredentials", x => x.Id);
                    table.CheckConstraint("CK_ApiCredentials_Revoked", "([RevokedAtUtc] IS NULL AND [RevokedBy] IS NULL) OR ([RevokedAtUtc] IS NOT NULL AND [RevokedBy] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_ApiCredentials_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalSchema: "devgate",
                        principalTable: "ApiClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApiCredentials_ApiCredentials_ReplacedByCredentialId",
                        column: x => x.ReplacedByCredentialId,
                        principalSchema: "devgate",
                        principalTable: "ApiCredentials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApiClientScopes",
                schema: "devgate",
                columns: table => new
                {
                    ApiClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApiScopeId = table.Column<int>(type: "int", nullable: false),
                    GrantedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GrantedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiClientScopes", x => new { x.ApiClientId, x.ApiScopeId });
                    table.ForeignKey(
                        name: "FK_ApiClientScopes_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalSchema: "devgate",
                        principalTable: "ApiClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApiClientScopes_ApiScopes_ApiScopeId",
                        column: x => x.ApiScopeId,
                        principalSchema: "devgate",
                        principalTable: "ApiScopes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionPlans",
                schema: "devgate",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RateLimitPolicyId = table.Column<int>(type: "int", nullable: false),
                    MonthlyQuota = table.Column<long>(type: "bigint", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionPlans", x => x.Id);
                    table.CheckConstraint("CK_SubscriptionPlans_Quota", "[MonthlyQuota] IS NULL OR [MonthlyQuota] > 0");
                    table.ForeignKey(
                        name: "FK_SubscriptionPlans_RateLimitPolicies_RateLimitPolicyId",
                        column: x => x.RateLimitPolicyId,
                        principalSchema: "devgate",
                        principalTable: "RateLimitPolicies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApiClientSubscriptions",
                schema: "devgate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApiClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubscriptionPlanId = table.Column<int>(type: "int", nullable: false),
                    StartsAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndsAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiClientSubscriptions", x => x.Id);
                    table.CheckConstraint("CK_ApiClientSubscriptions_Active", "([IsActive] = 1 AND [EndsAtUtc] IS NULL) OR ([IsActive] = 0 AND [EndsAtUtc] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_ApiClientSubscriptions_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalSchema: "devgate",
                        principalTable: "ApiClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApiClientSubscriptions_SubscriptionPlans_SubscriptionPlanId",
                        column: x => x.SubscriptionPlanId,
                        principalSchema: "devgate",
                        principalTable: "SubscriptionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "devgate",
                table: "ApiScopes",
                columns: new[] { "Id", "Description", "IsActive", "Name" },
                values: new object[,]
                {
                    { 1, "Read stock balances", true, "stock.read" },
                    { 2, "Reserve and release stock", true, "stock.reserve" },
                    { 3, "Read business requests", true, "requests.read" },
                    { 4, "Report incidents", true, "incidents.create" },
                    { 5, "Read this client's own usage", true, "usage.read" }
                });

            migrationBuilder.InsertData(
                schema: "devgate",
                table: "RateLimitPolicies",
                columns: new[] { "Id", "Algorithm", "Code", "IsActive", "PermitLimit", "WindowSeconds" },
                values: new object[,]
                {
                    { 1, "FixedWindow", "BASIC", true, 60, 60 },
                    { 2, "SlidingWindow", "STANDARD", true, 600, 60 },
                    { 3, "TokenBucket", "PREMIUM", true, 3000, 60 }
                });

            migrationBuilder.InsertData(
                schema: "devgate",
                table: "SubscriptionPlans",
                columns: new[] { "Id", "Code", "IsActive", "MonthlyQuota", "Name", "RateLimitPolicyId" },
                values: new object[,]
                {
                    { 1, "FREE", true, 10000L, "Free", 1 },
                    { 2, "STANDARD", true, 1000000L, "Standard", 2 },
                    { 3, "ENTERPRISE", true, null, "Enterprise", 3 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditRecords_ApiClientId_OccurredAtUtc",
                schema: "devgate",
                table: "AdminAuditRecords",
                columns: new[] { "ApiClientId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ApiClients_Name",
                schema: "devgate",
                table: "ApiClients",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiClientScopes_ApiScopeId",
                schema: "devgate",
                table: "ApiClientScopes",
                column: "ApiScopeId");

            migrationBuilder.CreateIndex(
                name: "IX_ApiClientSubscriptions_ApiClientId",
                schema: "devgate",
                table: "ApiClientSubscriptions",
                column: "ApiClientId",
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_ApiClientSubscriptions_SubscriptionPlanId",
                schema: "devgate",
                table: "ApiClientSubscriptions",
                column: "SubscriptionPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_ApiCredentials_ApiClientId",
                schema: "devgate",
                table: "ApiCredentials",
                column: "ApiClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ApiCredentials_KeyId",
                schema: "devgate",
                table: "ApiCredentials",
                column: "KeyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiCredentials_ReplacedByCredentialId",
                schema: "devgate",
                table: "ApiCredentials",
                column: "ReplacedByCredentialId");

            migrationBuilder.CreateIndex(
                name: "IX_ApiScopes_Name",
                schema: "devgate",
                table: "ApiScopes",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RateLimitPolicies_Code",
                schema: "devgate",
                table: "RateLimitPolicies",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPlans_Code",
                schema: "devgate",
                table: "SubscriptionPlans",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPlans_RateLimitPolicyId",
                schema: "devgate",
                table: "SubscriptionPlans",
                column: "RateLimitPolicyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdminAuditRecords",
                schema: "devgate");

            migrationBuilder.DropTable(
                name: "ApiClientScopes",
                schema: "devgate");

            migrationBuilder.DropTable(
                name: "ApiClientSubscriptions",
                schema: "devgate");

            migrationBuilder.DropTable(
                name: "ApiCredentials",
                schema: "devgate");

            migrationBuilder.DropTable(
                name: "ApiScopes",
                schema: "devgate");

            migrationBuilder.DropTable(
                name: "SubscriptionPlans",
                schema: "devgate");

            migrationBuilder.DropTable(
                name: "ApiClients",
                schema: "devgate");

            migrationBuilder.DropTable(
                name: "RateLimitPolicies",
                schema: "devgate");
        }
    }
}
