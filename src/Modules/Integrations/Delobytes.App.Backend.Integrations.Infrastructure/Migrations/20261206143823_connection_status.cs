using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Integrations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class connection_status : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Added before the old column is dropped: existing rows are derived from IsActive instead
            // of falling back to the CLR default, which would mark every connection as Provisioning.
            migrationBuilder.AddColumn<int>(
                name: "Status",
                schema: "integrations",
                table: "Connections",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql(
                """
                UPDATE integrations."Connections"
                SET "Status" = CASE WHEN "IsActive" THEN 1 ELSE 2 END;
                """);

            // The card equals a marketplace: at most one live connection per template. Older live
            // duplicates are demoted to Inactive (history is kept, their schedules keep their rows)
            // so the unique index below can be created on existing data.
            migrationBuilder.Sql(
                """
                UPDATE integrations."Connections" AS c
                SET "Status" = 2
                FROM (
                    SELECT "Id",
                           ROW_NUMBER() OVER (
                               PARTITION BY "TenantId", "SystemChannelTemplateId"
                               ORDER BY "CreatedAt" DESC, "Id" DESC) AS rn
                    FROM integrations."Connections"
                    WHERE "Status" IN (0, 1)
                ) AS ranked
                WHERE c."Id" = ranked."Id" AND ranked.rn > 1;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Connections_IsActive",
                schema: "integrations",
                table: "Connections");

            migrationBuilder.DropIndex(
                name: "IX_Connections_TenantId_ChannelId_Active",
                schema: "integrations",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "IsActive",
                schema: "integrations",
                table: "Connections");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_Status",
                schema: "integrations",
                table: "Connections",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_TenantId_ChannelId_Active",
                schema: "integrations",
                table: "Connections",
                columns: new[] { "TenantId", "ChannelId" },
                unique: true,
                filter: "\"Status\" IN (0, 1)");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_TenantId_SystemChannelTemplateId",
                schema: "integrations",
                table: "Connections",
                columns: new[] { "TenantId", "SystemChannelTemplateId" },
                unique: true,
                filter: "\"Status\" IN (0, 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                schema: "integrations",
                table: "Connections",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(
                """
                UPDATE integrations."Connections"
                SET "IsActive" = ("Status" = 1);
                """);

            migrationBuilder.DropIndex(
                name: "IX_Connections_Status",
                schema: "integrations",
                table: "Connections");

            migrationBuilder.DropIndex(
                name: "IX_Connections_TenantId_ChannelId_Active",
                schema: "integrations",
                table: "Connections");

            migrationBuilder.DropIndex(
                name: "IX_Connections_TenantId_SystemChannelTemplateId",
                schema: "integrations",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "Status",
                schema: "integrations",
                table: "Connections");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_IsActive",
                schema: "integrations",
                table: "Connections",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_TenantId_ChannelId_Active",
                schema: "integrations",
                table: "Connections",
                columns: new[] { "TenantId", "ChannelId" },
                unique: true,
                filter: "\"IsActive\"");
        }
    }
}
