using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialFinance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "finance");

            migrationBuilder.CreateTable(
                name: "OrderLineCosts",
                schema: "finance",
                columns: table => new
                {
                    OrderLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: true),
                    AsOfDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    UnitMaterialCost = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    UnitLogisticsCost = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    UnitPackagingCost = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    UnitLaborCost = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    UnitDirectCost = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    UnitTotalCost = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    TotalCost = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    IsComplete = table.Column<bool>(type: "boolean", nullable: false),
                    WarningTypes = table.Column<List<string>>(type: "text[]", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderLineCosts", x => x.OrderLineId);
                });

            migrationBuilder.CreateTable(
                name: "OrderLineRefs",
                schema: "finance",
                columns: table => new
                {
                    OrderLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalOrderId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExternalLineId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ExternalProductId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ChannelProductId = table.Column<Guid>(type: "uuid", nullable: true),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    OrderDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    IsCancelled = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderLineRefs", x => x.OrderLineId);
                });

            migrationBuilder.CreateTable(
                name: "PnlEntries",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ReportInstanceKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExternalEntryId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalOrderId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ExternalLineId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ExternalProductId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    Direction = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: false),
                    ImportedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SupersededByEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    SupersededAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PnlEntries", x => x.Id);
                    table.CheckConstraint("CK_PnlEntries_AmountNonNegative", "\"Amount\" >= 0");
                    table.CheckConstraint("CK_PnlEntries_LineOrOrder", "\"ExternalLineId\" IS NOT NULL OR \"ExternalOrderId\" IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "PnlFeedStates",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastJobRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastBatchAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastChangeAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastBatchAppended = table.Column<int>(type: "integer", nullable: false),
                    LastBatchDuplicates = table.Column<int>(type: "integer", nullable: false),
                    LastBatchFailed = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PnlFeedStates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PnlLineExpectations",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpectedType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ExpectedBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AmountEstimate = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClosureReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PnlLineExpectations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PnlLines",
                schema: "finance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderLineId = table.Column<Guid>(type: "uuid", nullable: false),
                    RevenueAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    RevenueSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CommissionAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    CommissionSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AcquiringAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    AcquiringSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DeliveryFeeAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    DeliveryFeeSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RefundAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    RefundSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CompensationAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    CompensationSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    NetRevenueAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    NetRevenueSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ControlTotalAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ControlDifferenceAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ProductionCostAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ProductionCostIsComplete = table.Column<bool>(type: "boolean", nullable: true),
                    SaleDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ReturnedQuantity = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    EntryCount = table.Column<int>(type: "integer", nullable: false),
                    ComputedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CompletenessState = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Complete"),
                    MissingDocumentTypes = table.Column<List<string>>(type: "text[]", nullable: false, defaultValueSql: "ARRAY[]::text[]"),
                    ExpectedBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    FinancialPeriodFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    FinancialPeriodTo = table.Column<DateOnly>(type: "date", nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PnlLines", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderLineCosts_TenantId",
                schema: "finance",
                table: "OrderLineCosts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLineCosts_TenantId_ProductId",
                schema: "finance",
                table: "OrderLineCosts",
                columns: new[] { "TenantId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderLineRefs_TenantId",
                schema: "finance",
                table: "OrderLineRefs",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLineRefs_TenantId_ChannelId_ExternalLineId",
                schema: "finance",
                table: "OrderLineRefs",
                columns: new[] { "TenantId", "ChannelId", "ExternalLineId" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderLineRefs_TenantId_ChannelId_ExternalOrderId_ExternalPr~",
                schema: "finance",
                table: "OrderLineRefs",
                columns: new[] { "TenantId", "ChannelId", "ExternalOrderId", "ExternalProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_PnlEntries_TenantId",
                schema: "finance",
                table: "PnlEntries",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PnlEntries_TenantId_ChannelId_ExternalLineId",
                schema: "finance",
                table: "PnlEntries",
                columns: new[] { "TenantId", "ChannelId", "ExternalLineId" },
                filter: "\"SupersededByEntryId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PnlEntries_TenantId_ChannelId_ExternalOrderId_ExternalProdu~",
                schema: "finance",
                table: "PnlEntries",
                columns: new[] { "TenantId", "ChannelId", "ExternalOrderId", "ExternalProductId" },
                filter: "\"SupersededByEntryId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PnlEntries_TenantId_ChannelId_Source_ReportInstanceKey_Exte~",
                schema: "finance",
                table: "PnlEntries",
                columns: new[] { "TenantId", "ChannelId", "Source", "ReportInstanceKey", "ExternalEntryId", "ExternalProductId", "Kind", "Type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PnlEntries_TenantId_DocumentDate",
                schema: "finance",
                table: "PnlEntries",
                columns: new[] { "TenantId", "DocumentDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PnlFeedStates_TenantId",
                schema: "finance",
                table: "PnlFeedStates",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PnlFeedStates_TenantId_ChannelId",
                schema: "finance",
                table: "PnlFeedStates",
                columns: new[] { "TenantId", "ChannelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PnlLineExpectations_TenantId",
                schema: "finance",
                table: "PnlLineExpectations",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PnlLineExpectations_TenantId_OrderLineId_ExpectedType",
                schema: "finance",
                table: "PnlLineExpectations",
                columns: new[] { "TenantId", "OrderLineId", "ExpectedType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PnlLineExpectations_TenantId_State_ExpectedBy",
                schema: "finance",
                table: "PnlLineExpectations",
                columns: new[] { "TenantId", "State", "ExpectedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_PnlLines_TenantId",
                schema: "finance",
                table: "PnlLines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PnlLines_TenantId_OrderLineId",
                schema: "finance",
                table: "PnlLines",
                columns: new[] { "TenantId", "OrderLineId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrderLineCosts",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "OrderLineRefs",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PnlEntries",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PnlFeedStates",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PnlLineExpectations",
                schema: "finance");

            migrationBuilder.DropTable(
                name: "PnlLines",
                schema: "finance");
        }
    }
}
