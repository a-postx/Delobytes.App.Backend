using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class channel_template_uniqueness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The card equals a marketplace. Channels created by hand under the old two-step flow could
            // repeat a template; older duplicates are archived rather than deleted, so their products,
            // costs and history stay reachable through the channel they are linked to.
            migrationBuilder.Sql(
                """
                UPDATE catalog."Channels" AS c
                SET "IsActive" = false
                FROM (
                    SELECT "Id",
                           ROW_NUMBER() OVER (
                               PARTITION BY "TenantId", "SystemChannelTemplateId"
                               ORDER BY "CreatedAt" DESC, "Id" DESC) AS rn
                    FROM catalog."Channels"
                    WHERE "IsActive" AND "SystemChannelTemplateId" IS NOT NULL
                ) AS ranked
                WHERE c."Id" = ranked."Id" AND ranked.rn > 1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Channels_TenantId_SystemChannelTemplateId_Active",
                schema: "catalog",
                table: "Channels",
                columns: new[] { "TenantId", "SystemChannelTemplateId" },
                unique: true,
                filter: "\"IsActive\" AND \"SystemChannelTemplateId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Channels_TenantId_SystemChannelTemplateId_Active",
                schema: "catalog",
                table: "Channels");
        }
    }
}
