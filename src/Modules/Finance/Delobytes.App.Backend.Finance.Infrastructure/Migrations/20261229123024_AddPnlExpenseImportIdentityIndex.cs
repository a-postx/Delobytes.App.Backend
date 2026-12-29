using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPnlExpenseImportIdentityIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "UX_PnlExpenseEntries_ImportIdentity",
                schema: "finance",
                table: "PnlExpenseEntries",
                columns: new[] { "TenantId", "Source", "ChannelId", "ReportInstanceKey", "ExternalEntryId", "CategoryId" },
                unique: true,
                filter: "\"ExternalEntryId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_PnlExpenseEntries_ImportIdentity",
                schema: "finance",
                table: "PnlExpenseEntries");
        }
    }
}
