using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderLineRefProductId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ProductId",
                schema: "finance",
                table: "OrderLineRefs",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE finance."OrderLineRefs" AS r
                SET "ProductId" = c."ProductId"
                FROM finance."OrderLineCosts" AS c
                WHERE c."OrderLineId" = r."OrderLineId"
                  AND c."TenantId" = r."TenantId"
                  AND c."ProductId" IS NOT NULL
                  AND r."ProductId" IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_PnlLines_TenantId_SaleDate",
                schema: "finance",
                table: "PnlLines",
                columns: new[] { "TenantId", "SaleDate" },
                filter: "\"SaleDate\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PnlLines_TenantId_SaleDate",
                schema: "finance",
                table: "PnlLines");

            migrationBuilder.DropColumn(
                name: "ProductId",
                schema: "finance",
                table: "OrderLineRefs");
        }
    }
}
