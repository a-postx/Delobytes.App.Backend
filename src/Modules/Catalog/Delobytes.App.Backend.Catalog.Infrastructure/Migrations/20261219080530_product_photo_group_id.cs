using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class product_photo_group_id : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "GroupId",
                schema: "catalog",
                table: "ProductPhotos",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Existing rows are grouped by their logical photo slot: both size variants of a photo
            // share ProductId and DisplayOrder, so they receive one stable GroupId.
            migrationBuilder.Sql(
                @"UPDATE catalog.""ProductPhotos"" AS p
                SET ""GroupId"" = g.""GroupId""
                FROM (
                    SELECT
                        ""TenantId"",
                        ""ProductId"",
                        ""DisplayOrder"",
                        gen_random_uuid() AS ""GroupId""
                    FROM catalog.""ProductPhotos""
                    GROUP BY ""TenantId"", ""ProductId"", ""DisplayOrder""
                ) AS g
                WHERE p.""TenantId"" = g.""TenantId""
                    AND p.""ProductId"" = g.""ProductId""
                    AND p.""DisplayOrder"" = g.""DisplayOrder"";");

            migrationBuilder.Sql(
                @"ALTER TABLE catalog.""ProductPhotos"" ALTER COLUMN ""GroupId"" DROP DEFAULT;");

            migrationBuilder.CreateIndex(
                name: "IX_ProductPhotos_TenantId_ProductId_GroupId_SizeVariant",
                schema: "catalog",
                table: "ProductPhotos",
                columns: new[] { "TenantId", "ProductId", "GroupId", "SizeVariant" },
                unique: true,
                filter: "\"Status\" <> 3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductPhotos_TenantId_ProductId_GroupId_SizeVariant",
                schema: "catalog",
                table: "ProductPhotos");

            migrationBuilder.DropColumn(
                name: "GroupId",
                schema: "catalog",
                table: "ProductPhotos");
        }
    }
}
