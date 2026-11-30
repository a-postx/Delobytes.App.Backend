using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class add_ProductDirectCosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DirectCost",
                schema: "catalog",
                table: "ProductCostSnapshots",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProductDirectCosts",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountPerUnit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductDirectCosts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductDirectCosts_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductDirectCosts_ProductId_ValidTo",
                schema: "catalog",
                table: "ProductDirectCosts",
                columns: new[] { "ProductId", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductDirectCosts_TenantId",
                schema: "catalog",
                table: "ProductDirectCosts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductDirectCosts_TenantId_ProductId_ValidFrom",
                schema: "catalog",
                table: "ProductDirectCosts",
                columns: new[] { "TenantId", "ProductId", "ValidFrom" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductDirectCosts",
                schema: "catalog");

            migrationBuilder.DropColumn(
                name: "DirectCost",
                schema: "catalog",
                table: "ProductCostSnapshots");
        }
    }
}
