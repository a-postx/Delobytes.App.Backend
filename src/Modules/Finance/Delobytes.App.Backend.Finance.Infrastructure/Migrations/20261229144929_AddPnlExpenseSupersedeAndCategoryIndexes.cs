using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPnlExpenseSupersedeAndCategoryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PnlExpenseEntries_TenantId_PeriodFrom_PeriodTo",
                schema: "finance",
                table: "PnlExpenseEntries");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SupersededAt",
                schema: "finance",
                table: "PnlExpenseEntries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SupersededByEntryId",
                schema: "finance",
                table: "PnlExpenseEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseEntries_TenantId_PeriodTo_PeriodFrom",
                schema: "finance",
                table: "PnlExpenseEntries",
                columns: new[] { "TenantId", "PeriodTo", "PeriodFrom" },
                filter: "\"SupersededByEntryId\" IS NULL");

            // Old imports overwrote the row in place, but a manual or failed run could have left
            // two current rows for the same imported fact. Keep the newest one current before the
            // partial unique index is created.
            migrationBuilder.Sql(
                """
                UPDATE finance."PnlExpenseEntries" AS e
                SET "SupersededByEntryId" = d."keep_id",
                    "SupersededAt" = now()
                FROM (
                    SELECT "Id",
                           first_value("Id") OVER (
                               PARTITION BY "TenantId", "Source", "ChannelId", "CategoryId", "ExternalEntryId"
                               ORDER BY "PeriodFrom" DESC, "CreatedAt" DESC, "Id" DESC) AS "keep_id",
                           row_number() OVER (
                               PARTITION BY "TenantId", "Source", "ChannelId", "CategoryId", "ExternalEntryId"
                               ORDER BY "PeriodFrom" DESC, "CreatedAt" DESC, "Id" DESC) AS "row_number"
                    FROM finance."PnlExpenseEntries"
                    WHERE "ExternalEntryId" IS NOT NULL AND "SupersededByEntryId" IS NULL
                ) AS d
                WHERE e."Id" = d."Id" AND d."row_number" > 1
                """);

            migrationBuilder.CreateIndex(
                name: "UX_PnlExpenseEntries_CurrentImportIdentity",
                schema: "finance",
                table: "PnlExpenseEntries",
                columns: new[] { "TenantId", "Source", "ChannelId", "CategoryId", "ExternalEntryId" },
                unique: true,
                filter: "\"ExternalEntryId\" IS NOT NULL AND \"SupersededByEntryId\" IS NULL");

            // EF Core cannot describe an expression index in the model, so the case-insensitive
            // uniqueness of the category name lives in this raw migration.
            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX "UX_PnlExpenseCategories_TenantId_LowerName"
                ON finance."PnlExpenseCategories" ("TenantId", lower("Name"))
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP INDEX finance."UX_PnlExpenseCategories_TenantId_LowerName"
                """);

            migrationBuilder.DropIndex(
                name: "IX_PnlExpenseEntries_TenantId_PeriodTo_PeriodFrom",
                schema: "finance",
                table: "PnlExpenseEntries");

            migrationBuilder.DropIndex(
                name: "UX_PnlExpenseEntries_CurrentImportIdentity",
                schema: "finance",
                table: "PnlExpenseEntries");

            migrationBuilder.DropColumn(
                name: "SupersededAt",
                schema: "finance",
                table: "PnlExpenseEntries");

            migrationBuilder.DropColumn(
                name: "SupersededByEntryId",
                schema: "finance",
                table: "PnlExpenseEntries");

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseEntries_TenantId_PeriodFrom_PeriodTo",
                schema: "finance",
                table: "PnlExpenseEntries",
                columns: new[] { "TenantId", "PeriodFrom", "PeriodTo" });
        }
    }
}
