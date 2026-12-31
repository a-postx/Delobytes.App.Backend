using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPnlExpenseAndOrderLineRefIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseEntries_TenantId_ExternalEntryId",
                schema: "finance",
                table: "PnlExpenseEntries",
                columns: new[] { "TenantId", "ExternalEntryId" },
                filter: "\"ExternalEntryId\" IS NOT NULL AND \"SupersededByEntryId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLineRefs_TenantId_ChannelId_ExternalProductId",
                schema: "finance",
                table: "OrderLineRefs",
                columns: new[] { "TenantId", "ChannelId", "ExternalProductId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PnlExpenseEntries_TenantId_ExternalEntryId",
                schema: "finance",
                table: "PnlExpenseEntries");

            migrationBuilder.DropIndex(
                name: "IX_OrderLineRefs_TenantId_ChannelId_ExternalProductId",
                schema: "finance",
                table: "OrderLineRefs");
        }
    }
}
