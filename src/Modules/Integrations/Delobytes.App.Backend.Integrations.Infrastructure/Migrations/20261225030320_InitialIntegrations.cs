using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Integrations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialIntegrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "integrations");

            migrationBuilder.CreateTable(
                name: "JobTypeConfigurations",
                schema: "integrations",
                columns: table => new
                {
                    JobType = table.Column<int>(type: "integer", nullable: false),
                    TimeoutMinutes = table.Column<int>(type: "integer", nullable: false),
                    BatchSize = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobTypeConfigurations", x => x.JobType);
                });

            migrationBuilder.CreateTable(
                name: "SystemChannelTemplates",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ApiBaseUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ApiVersion = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemChannelTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WildberriesMethodThrottles",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    KeyFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Method = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NextRequestAllowedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CurrentIntervalSeconds = table.Column<int>(type: "integer", nullable: false),
                    LastLimit = table.Column<int>(type: "integer", nullable: true),
                    LastRemaining = table.Column<int>(type: "integer", nullable: true),
                    LastRetryAfterSeconds = table.Column<int>(type: "integer", nullable: true),
                    LastStatusCode = table.Column<int>(type: "integer", nullable: true),
                    ObservedWindowSeconds = table.Column<int>(type: "integer", nullable: true),
                    SuccessStreak = table.Column<int>(type: "integer", nullable: false),
                    LastRequestAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WildberriesMethodThrottles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Connections",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    SystemChannelTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ApiKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ApiSecret = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Settings = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CustomerName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CustomerLegalName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CustomerInn = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ConsecutiveCredentialRejections = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    LastSyncAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Connections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Connections_SystemChannelTemplates_SystemChannelTemplateId",
                        column: x => x.SystemChannelTemplateId,
                        principalSchema: "integrations",
                        principalTable: "SystemChannelTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SystemChannelEndpoints",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SystemChannelTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    EndpointType = table.Column<int>(type: "integer", nullable: false),
                    BaseUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemChannelEndpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SystemChannelEndpoints_SystemChannelTemplates_SystemChannel~",
                        column: x => x.SystemChannelTemplateId,
                        principalSchema: "integrations",
                        principalTable: "SystemChannelTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JobRuns",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobType = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    RecordsCreated = table.Column<int>(type: "integer", nullable: false),
                    RecordsUpdated = table.Column<int>(type: "integer", nullable: false),
                    RecordsSkipped = table.Column<int>(type: "integer", nullable: false),
                    RecordsFailed = table.Column<int>(type: "integer", nullable: false),
                    NotBefore = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    ExpectedBatchCount = table.Column<int>(type: "integer", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobRuns_Connections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalSchema: "integrations",
                        principalTable: "Connections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "JobSchedules",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobType = table.Column<int>(type: "integer", nullable: false),
                    CronExpression = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LastRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NextRunAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobSchedules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobSchedules_Connections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalSchema: "integrations",
                        principalTable: "Connections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OrdersBackfillStates",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobType = table.Column<int>(type: "integer", nullable: false),
                    NextDayToFetch = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    OldestDayInScope = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsCompleted = table.Column<bool>(type: "boolean", nullable: false),
                    CatchUpNextDay = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    HandoverWatermark = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrdersBackfillStates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrdersBackfillStates_Connections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalSchema: "integrations",
                        principalTable: "Connections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "JobCheckpoints",
                schema: "integrations",
                columns: table => new
                {
                    JobRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Payload = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobCheckpoints", x => x.JobRunId);
                    table.ForeignKey(
                        name: "FK_JobCheckpoints_JobRuns_JobRunId",
                        column: x => x.JobRunId,
                        principalSchema: "integrations",
                        principalTable: "JobRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JobRunBatchResults",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecordsProcessed = table.Column<int>(type: "integer", nullable: false),
                    RecordsCreated = table.Column<int>(type: "integer", nullable: false),
                    RecordsUpdated = table.Column<int>(type: "integer", nullable: false),
                    RecordsSkipped = table.Column<int>(type: "integer", nullable: false),
                    RecordsFailed = table.Column<int>(type: "integer", nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsLastBatch = table.Column<bool>(type: "boolean", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobRunBatchResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobRunBatchResults_JobRuns_JobRunId",
                        column: x => x.JobRunId,
                        principalSchema: "integrations",
                        principalTable: "JobRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductsImportJobs",
                schema: "integrations",
                columns: table => new
                {
                    JobRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    TotalImportBatches = table.Column<int>(type: "integer", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductsImportJobs", x => x.JobRunId);
                    table.ForeignKey(
                        name: "FK_ProductsImportJobs_JobRuns_JobRunId",
                        column: x => x.JobRunId,
                        principalSchema: "integrations",
                        principalTable: "JobRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RawApiResponses",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: true),
                    ChannelRequestId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Endpoint = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    RequestPayload = table.Column<string>(type: "text", nullable: false),
                    ResponsePayload = table.Column<string>(type: "text", nullable: false),
                    HttpStatusCode = table.Column<int>(type: "integer", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RawApiResponses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RawApiResponses_JobRuns_JobRunId",
                        column: x => x.JobRunId,
                        principalSchema: "integrations",
                        principalTable: "JobRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SyncCheckpoints",
                schema: "integrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobType = table.Column<int>(type: "integer", nullable: false),
                    LastChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastSuccessAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastJobRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncCheckpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SyncCheckpoints_Connections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalSchema: "integrations",
                        principalTable: "Connections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SyncCheckpoints_JobRuns_LastJobRunId",
                        column: x => x.LastJobRunId,
                        principalSchema: "integrations",
                        principalTable: "JobRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Connections_ChannelId",
                schema: "integrations",
                table: "Connections",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_LastSyncAt",
                schema: "integrations",
                table: "Connections",
                column: "LastSyncAt");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_Status",
                schema: "integrations",
                table: "Connections",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_SystemChannelTemplateId",
                schema: "integrations",
                table: "Connections",
                column: "SystemChannelTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_Connections_TenantId",
                schema: "integrations",
                table: "Connections",
                column: "TenantId");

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

            migrationBuilder.CreateIndex(
                name: "IX_JobCheckpoints_TenantId",
                schema: "integrations",
                table: "JobCheckpoints",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_JobRunBatchResults_JobRunId",
                schema: "integrations",
                table: "JobRunBatchResults",
                column: "JobRunId");

            migrationBuilder.CreateIndex(
                name: "IX_JobRunBatchResults_MessageId",
                schema: "integrations",
                table: "JobRunBatchResults",
                column: "MessageId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobRunBatchResults_TenantId",
                schema: "integrations",
                table: "JobRunBatchResults",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_ActivePerConnectionType",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "ConnectionId", "JobType" },
                unique: true,
                filter: "\"Status\" IN (0, 1) AND \"NotBefore\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_ConnectionId_JobType_CreatedAt_Id",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "ConnectionId", "JobType", "CreatedAt", "Id" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_ConnectionId_JobType_Status",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "ConnectionId", "JobType", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_ConnectionId_JobType_SuccessCompletedAt",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "ConnectionId", "JobType", "CompletedAt" },
                descending: new[] { false, false, true },
                filter: "\"Status\" = 2");

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_Status_StartedAt",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "Status", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_TenantId",
                schema: "integrations",
                table: "JobRuns",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_TenantId_CreatedAt_Id",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "TenantId", "CreatedAt", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedules_ConnectionId_JobType",
                schema: "integrations",
                table: "JobSchedules",
                columns: new[] { "ConnectionId", "JobType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedules_IsEnabled_NextRunAt",
                schema: "integrations",
                table: "JobSchedules",
                columns: new[] { "IsEnabled", "NextRunAt" });

            migrationBuilder.CreateIndex(
                name: "IX_JobSchedules_TenantId",
                schema: "integrations",
                table: "JobSchedules",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_OrdersBackfillStates_ConnectionId_JobType",
                schema: "integrations",
                table: "OrdersBackfillStates",
                columns: new[] { "ConnectionId", "JobType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrdersBackfillStates_TenantId",
                schema: "integrations",
                table: "OrdersBackfillStates",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductsImportJobs_TenantId",
                schema: "integrations",
                table: "ProductsImportJobs",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_RawApiResponses_ChannelRequestId",
                schema: "integrations",
                table: "RawApiResponses",
                column: "ChannelRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_RawApiResponses_ConnectionId",
                schema: "integrations",
                table: "RawApiResponses",
                column: "ConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_RawApiResponses_HttpStatusCode",
                schema: "integrations",
                table: "RawApiResponses",
                column: "HttpStatusCode");

            migrationBuilder.CreateIndex(
                name: "IX_RawApiResponses_JobRunId",
                schema: "integrations",
                table: "RawApiResponses",
                column: "JobRunId");

            migrationBuilder.CreateIndex(
                name: "IX_RawApiResponses_ReceivedAt",
                schema: "integrations",
                table: "RawApiResponses",
                column: "ReceivedAt");

            migrationBuilder.CreateIndex(
                name: "IX_RawApiResponses_TenantId",
                schema: "integrations",
                table: "RawApiResponses",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_SyncCheckpoints_ConnectionId_JobType",
                schema: "integrations",
                table: "SyncCheckpoints",
                columns: new[] { "ConnectionId", "JobType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SyncCheckpoints_LastJobRunId",
                schema: "integrations",
                table: "SyncCheckpoints",
                column: "LastJobRunId");

            migrationBuilder.CreateIndex(
                name: "IX_SyncCheckpoints_TenantId",
                schema: "integrations",
                table: "SyncCheckpoints",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemChannelEndpoints_IsActive",
                schema: "integrations",
                table: "SystemChannelEndpoints",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_SystemChannelEndpoints_SystemChannelTemplateId_EndpointType",
                schema: "integrations",
                table: "SystemChannelEndpoints",
                columns: new[] { "SystemChannelTemplateId", "EndpointType" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SystemChannelTemplates_Code",
                schema: "integrations",
                table: "SystemChannelTemplates",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SystemChannelTemplates_IsActive",
                schema: "integrations",
                table: "SystemChannelTemplates",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_WildberriesMethodThrottles_KeyFingerprint_Method",
                schema: "integrations",
                table: "WildberriesMethodThrottles",
                columns: new[] { "KeyFingerprint", "Method" },
                unique: true);

            // Reference data. Ids are fixed only so a fresh database gets deterministic rows;
            // natural keys plus ON CONFLICT keep the seed safe if rows already exist.
            migrationBuilder.Sql(@"INSERT INTO integrations.""SystemChannelTemplates""
    (""Id"", ""Code"", ""DisplayName"", ""ApiBaseUrl"", ""ApiVersion"", ""Description"", ""IsActive"", ""CreatedAt"")
VALUES
    ('11111111-1111-4111-8111-111111111111', 'wildberries', 'Wildberries', 'https://suppliers-api.wildberries.ru', 'v1', 'Интеграция с Wildberries', true, now()),
    ('22222222-2222-4222-8222-222222222222', 'ozon', 'Ozon', 'https://api-seller.ozon.ru', 'v3', 'Интеграция с Ozon', true, now()),
    ('33333333-3333-4333-8333-333333333333', 'yandex.kit', 'Яндекс.Кит', 'https://api.kit.yandex.net/v1', 'v1', 'Интеграция с Яндекс.Кит', true, now())
ON CONFLICT (""Code"") DO NOTHING;");

            migrationBuilder.Sql(@"INSERT INTO integrations.""SystemChannelEndpoints""
    (""Id"", ""SystemChannelTemplateId"", ""EndpointType"", ""BaseUrl"", ""Description"", ""IsActive"", ""CreatedAt"")
SELECT v.""Id""::uuid, t.""Id"", v.""EndpointType"", v.""BaseUrl"", v.""Description"", true, now()
FROM (VALUES
    ('10000000-0000-4000-8000-000000000001', 'wildberries', 0, 'https://common-api.wildberries.ru', 'Общие операции WB (информация о продавце)'),
    ('10000000-0000-4000-8000-000000000002', 'wildberries', 1, 'https://content-api.wildberries.ru', 'Управление каталогом и товарами WB'),
    ('10000000-0000-4000-8000-000000000003', 'wildberries', 3, 'https://statistics-api.wildberries.ru', 'Статистика и отчёты WB'),
    ('10000000-0000-4000-8000-000000000004', 'wildberries', 6, 'https://seller-analytics-api.wildberries.ru', 'Аналитика продавца WB'),
    ('10000000-0000-4000-8000-000000000005', 'wildberries', 7, 'https://suppliers-api.wildberries.ru', 'API поставщиков WB'),
    ('10000000-0000-4000-8000-000000000006', 'wildberries', 4, 'https://discounts-prices-api.wildberries.ru', 'Управление ценами WB'),
    ('10000000-0000-4000-8000-000000000007', 'wildberries', 5, 'https://advert-api.wildberries.ru', 'Рекламные кампании WB'),
    ('10000000-0000-4000-8000-000000000008', 'wildberries', 8, 'https://finance-api.wildberries.ru', 'Финансовые отчёты WB'),
    ('10000000-0000-4000-8000-000000000009', 'ozon', 0, 'https://api-seller.ozon.ru', 'Все операции Ozon'),
    ('10000000-0000-4000-8000-000000000010', 'ozon', 8, 'https://api-seller.ozon.ru', 'Финансовые начисления Ozon')
) AS v (""Id"", ""Code"", ""EndpointType"", ""BaseUrl"", ""Description"")
JOIN integrations.""SystemChannelTemplates"" AS t ON t.""Code"" = v.""Code""
ON CONFLICT (""SystemChannelTemplateId"", ""EndpointType"") DO NOTHING;");

            migrationBuilder.Sql(@"INSERT INTO integrations.""JobTypeConfigurations"" (""JobType"", ""TimeoutMinutes"", ""BatchSize"")
VALUES
    (2, 60, 50),
    (3, 30, 100),
    (4, 30, 100),
    (5, 30, 100),
    (6, 60, 200),
    (7, 180, 1000),
    (8, 180, 1000)
ON CONFLICT (""JobType"") DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobCheckpoints",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "JobRunBatchResults",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "JobSchedules",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "JobTypeConfigurations",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "OrdersBackfillStates",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "ProductsImportJobs",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "RawApiResponses",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "SyncCheckpoints",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "SystemChannelEndpoints",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "WildberriesMethodThrottles",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "JobRuns",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "Connections",
                schema: "integrations");

            migrationBuilder.DropTable(
                name: "SystemChannelTemplates",
                schema: "integrations");
        }
    }
}
