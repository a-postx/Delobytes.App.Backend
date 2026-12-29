using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPnlExpenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PnlExpenseCategories",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsSystem = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PnlExpenseCategories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PnlExpenseEntries",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Direction = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ExternalEntryId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ReportInstanceKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PnlExpenseEntries", x => x.Id);
                    table.CheckConstraint("CK_PnlExpenseEntries_AmountNonNegative", "\"Amount\" >= 0");
                    table.CheckConstraint("CK_PnlExpenseEntries_PeriodOrder", "\"PeriodFrom\" <= \"PeriodTo\"");
                    table.ForeignKey(
                        name: "FK_PnlExpenseEntries_PnlExpenseCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalSchema: "finance",
                        principalTable: "PnlExpenseCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseCategories_TenantId",
                schema: "finance",
                table: "PnlExpenseCategories",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseCategories_TenantId_Code",
                schema: "finance",
                table: "PnlExpenseCategories",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseCategories_TenantId_SortOrder",
                schema: "finance",
                table: "PnlExpenseCategories",
                columns: new[] { "TenantId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseEntries_CategoryId",
                schema: "finance",
                table: "PnlExpenseEntries",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseEntries_TenantId",
                schema: "finance",
                table: "PnlExpenseEntries",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseEntries_TenantId_CategoryId",
                schema: "finance",
                table: "PnlExpenseEntries",
                columns: new[] { "TenantId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseEntries_TenantId_ChannelId",
                schema: "finance",
                table: "PnlExpenseEntries",
                columns: new[] { "TenantId", "ChannelId" });

            migrationBuilder.CreateIndex(
                name: "IX_PnlExpenseEntries_TenantId_PeriodFrom_PeriodTo",
                schema: "finance",
                table: "PnlExpenseEntries",
                columns: new[] { "TenantId", "PeriodFrom", "PeriodTo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PnlExpenseEntries",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PnlExpenseCategories",
                schema: "finance");
        }
    }
}
