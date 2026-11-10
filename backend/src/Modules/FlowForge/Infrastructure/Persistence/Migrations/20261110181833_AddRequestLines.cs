using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ForgeSuite.Modules.FlowForge.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRequestLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RequestLines",
                schema: "flowforge",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BusinessRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LineNumber = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    ReservationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestLines", x => x.Id);
                    table.CheckConstraint("CK_RequestLines_Quantity", "[Quantity] > 0");
                    table.ForeignKey(
                        name: "FK_RequestLines_BusinessRequests_BusinessRequestId",
                        column: x => x.BusinessRequestId,
                        principalSchema: "flowforge",
                        principalTable: "BusinessRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RequestLines_BusinessRequestId_LineNumber",
                schema: "flowforge",
                table: "RequestLines",
                columns: new[] { "BusinessRequestId", "LineNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RequestLines_BusinessRequestId_ProductId_WarehouseId",
                schema: "flowforge",
                table: "RequestLines",
                columns: new[] { "BusinessRequestId", "ProductId", "WarehouseId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RequestLines",
                schema: "flowforge");
        }
    }
}
