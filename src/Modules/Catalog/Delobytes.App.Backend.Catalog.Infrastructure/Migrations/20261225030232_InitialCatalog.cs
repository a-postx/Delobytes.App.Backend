using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "catalog");

            migrationBuilder.CreateTable(
                name: "Channels",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SystemChannelTemplateId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    CustomApiUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsCustom = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Channels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Components",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Category = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Components", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "NumberingSchemes",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    EntityKind = table.Column<int>(type: "integer", nullable: false),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NumberingSchemes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "NumberingSequences",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    StartNumber = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    Step = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    EndNumber = table.Column<int>(type: "integer", nullable: true),
                    NextNumber = table.Column<int>(type: "integer", nullable: false),
                    WarnOnClose = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    WarnIfNotContinuous = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    ManualNumbering = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NumberingSequences", x => x.Id);
                    table.CheckConstraint("CK_NumberingSequences_Step", "\"Step\" > 0");
                });

            migrationBuilder.CreateTable(
                name: "Products",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Sku = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Description = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreationSource = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ArchivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    DeletionRequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Products", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Suppliers",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Inn = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Suppliers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkRates",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkRates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "NumberingSegments",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SchemeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    ConstantValue = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    NumberingSequenceId = table.Column<Guid>(type: "uuid", nullable: true),
                    Length = table.Column<int>(type: "integer", nullable: true),
                    SeparatorAfter = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NumberingSegments", x => x.Id);
                    table.CheckConstraint("CK_NumberingSegments_AutoNumber", "(\"Type\" = 2 AND \"NumberingSequenceId\" IS NOT NULL) OR \"Type\" <> 2");
                    table.CheckConstraint("CK_NumberingSegments_Constant", "(\"Type\" = 1 AND \"ConstantValue\" IS NOT NULL) OR \"Type\" <> 1");
                    table.CheckConstraint("CK_NumberingSegments_Order", "\"Order\" > 0");
                    table.ForeignKey(
                        name: "FK_NumberingSegments_NumberingSchemes_SchemeId",
                        column: x => x.SchemeId,
                        principalSchema: "catalog",
                        principalTable: "NumberingSchemes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NumberingSegments_NumberingSequences_NumberingSequenceId",
                        column: x => x.NumberingSequenceId,
                        principalSchema: "catalog",
                        principalTable: "NumberingSequences",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BomLines",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    ComponentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BomLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BomLines_Components_ComponentId",
                        column: x => x.ComponentId,
                        principalSchema: "catalog",
                        principalTable: "Components",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BomLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChannelProducts",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalProductId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ExternalSku = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Name = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Description = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    ChannelSpecificData = table.Column<string>(type: "text", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Unknown"),
                    ExternalStatus = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    LastSyncedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelProducts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChannelProducts_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "catalog",
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChannelProducts_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PackingUnits",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    LengthCm = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    WidthCm = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    HeightCm = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    WeightKg = table.Column<decimal>(type: "numeric(8,3)", precision: 8, scale: 3, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PackingUnits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PackingUnits_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalSchema: "catalog",
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PackingUnits_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductBarcodes",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    Value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductBarcodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductBarcodes_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductDirectCosts",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountPerUnit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidTo = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductDirectCosts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductDirectCosts_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductPhotos",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    SizeVariant = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    OriginalFileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Width = table.Column<int>(type: "integer", nullable: true),
                    Height = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    LastCheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductPhotos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductPhotos_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ComponentPrices",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ComponentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PricePerUnit = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    SupplierId = table.Column<Guid>(type: "uuid", nullable: true),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComponentPrices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComponentPrices_Components_ComponentId",
                        column: x => x.ComponentId,
                        principalSchema: "catalog",
                        principalTable: "Components",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ComponentPrices_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalSchema: "catalog",
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductWorkRates",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkRateId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssemblyRatePerDay = table.Column<int>(type: "integer", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RemovedFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductWorkRates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductWorkRates_Products_ProductId",
                        column: x => x.ProductId,
                        principalSchema: "catalog",
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductWorkRates_WorkRates_WorkRateId",
                        column: x => x.WorkRateId,
                        principalSchema: "catalog",
                        principalTable: "WorkRates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkRateVersions",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkRateId = table.Column<Guid>(type: "uuid", nullable: false),
                    DailyWage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkRateVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkRateVersions_WorkRates_WorkRateId",
                        column: x => x.WorkRateId,
                        principalSchema: "catalog",
                        principalTable: "WorkRates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChannelProductBarcodes",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    Value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelProductBarcodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChannelProductBarcodes_ChannelProducts_ChannelProductId",
                        column: x => x.ChannelProductId,
                        principalSchema: "catalog",
                        principalTable: "ChannelProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChannelProductPhotos",
                schema: "catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    SizeVariant = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Width = table.Column<int>(type: "integer", nullable: true),
                    Height = table.Column<int>(type: "integer", nullable: true),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    LastCheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelProductPhotos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChannelProductPhotos_ChannelProducts_ChannelProductId",
                        column: x => x.ChannelProductId,
                        principalSchema: "catalog",
                        principalTable: "ChannelProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BomLines_ComponentId",
                schema: "catalog",
                table: "BomLines",
                column: "ComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_BomLines_ProductId_ComponentId_ValidFrom",
                schema: "catalog",
                table: "BomLines",
                columns: new[] { "ProductId", "ComponentId", "ValidFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_BomLines_ProductId_ValidTo",
                schema: "catalog",
                table: "BomLines",
                columns: new[] { "ProductId", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_BomLines_TenantId",
                schema: "catalog",
                table: "BomLines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProductBarcodes_ChannelProductId",
                schema: "catalog",
                table: "ChannelProductBarcodes",
                column: "ChannelProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProductBarcodes_TenantId",
                schema: "catalog",
                table: "ChannelProductBarcodes",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProductBarcodes_TenantId_ChannelProductId_Value",
                schema: "catalog",
                table: "ChannelProductBarcodes",
                columns: new[] { "TenantId", "ChannelProductId", "Value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProductBarcodes_TenantId_Value",
                schema: "catalog",
                table: "ChannelProductBarcodes",
                columns: new[] { "TenantId", "Value" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProductPhotos_ChannelProductId",
                schema: "catalog",
                table: "ChannelProductPhotos",
                column: "ChannelProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProductPhotos_TenantId",
                schema: "catalog",
                table: "ChannelProductPhotos",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProductPhotos_TenantId_ChannelProductId_ExternalId",
                schema: "catalog",
                table: "ChannelProductPhotos",
                columns: new[] { "TenantId", "ChannelProductId", "ExternalId" },
                unique: true,
                filter: "\"Status\" <> 3");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProductPhotos_TenantId_ContentHash",
                schema: "catalog",
                table: "ChannelProductPhotos",
                columns: new[] { "TenantId", "ContentHash" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProducts_Channel_ExternalProduct",
                schema: "catalog",
                table: "ChannelProducts",
                columns: new[] { "ChannelId", "ExternalProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProducts_ChannelId",
                schema: "catalog",
                table: "ChannelProducts",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProducts_LastSyncedAt",
                schema: "catalog",
                table: "ChannelProducts",
                column: "LastSyncedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProducts_ProductId_ChannelId",
                schema: "catalog",
                table: "ChannelProducts",
                columns: new[] { "ProductId", "ChannelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProducts_TenantId",
                schema: "catalog",
                table: "ChannelProducts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_Code",
                schema: "catalog",
                table: "Channels",
                column: "Code");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_IsActive",
                schema: "catalog",
                table: "Channels",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_IsCustom",
                schema: "catalog",
                table: "Channels",
                column: "IsCustom");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_SystemChannelTemplateId",
                schema: "catalog",
                table: "Channels",
                column: "SystemChannelTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_TenantId",
                schema: "catalog",
                table: "Channels",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_TenantId_SystemChannelTemplateId_Active",
                schema: "catalog",
                table: "Channels",
                columns: new[] { "TenantId", "SystemChannelTemplateId" },
                unique: true,
                filter: "\"IsActive\" AND \"SystemChannelTemplateId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentPrices_ComponentId",
                schema: "catalog",
                table: "ComponentPrices",
                column: "ComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentPrices_IsActive",
                schema: "catalog",
                table: "ComponentPrices",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentPrices_SupplierId",
                schema: "catalog",
                table: "ComponentPrices",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentPrices_TenantId",
                schema: "catalog",
                table: "ComponentPrices",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ComponentPrices_TenantId_ComponentId_ValidFrom",
                schema: "catalog",
                table: "ComponentPrices",
                columns: new[] { "TenantId", "ComponentId", "ValidFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_Components_IsActive",
                schema: "catalog",
                table: "Components",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_Components_TenantId",
                schema: "catalog",
                table: "Components",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_NumberingSchemes_TenantId",
                schema: "catalog",
                table: "NumberingSchemes",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_NumberingSchemes_TenantId_Code",
                schema: "catalog",
                table: "NumberingSchemes",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NumberingSchemes_TenantId_Kind_Default",
                schema: "catalog",
                table: "NumberingSchemes",
                columns: new[] { "TenantId", "EntityKind" },
                unique: true,
                filter: "\"IsDefault\"");

            migrationBuilder.CreateIndex(
                name: "IX_NumberingSegments_NumberingSequenceId",
                schema: "catalog",
                table: "NumberingSegments",
                column: "NumberingSequenceId");

            migrationBuilder.CreateIndex(
                name: "IX_NumberingSegments_SchemeId_Order",
                schema: "catalog",
                table: "NumberingSegments",
                columns: new[] { "SchemeId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NumberingSegments_TenantId",
                schema: "catalog",
                table: "NumberingSegments",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_NumberingSequences_TenantId",
                schema: "catalog",
                table: "NumberingSequences",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PackingUnits_ChannelId",
                schema: "catalog",
                table: "PackingUnits",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_PackingUnits_Product_Canonical",
                schema: "catalog",
                table: "PackingUnits",
                column: "ProductId",
                unique: true,
                filter: "\"ChannelId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PackingUnits_Product_Channel",
                schema: "catalog",
                table: "PackingUnits",
                columns: new[] { "ProductId", "ChannelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PackingUnits_TenantId",
                schema: "catalog",
                table: "PackingUnits",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductBarcodes_ProductId",
                schema: "catalog",
                table: "ProductBarcodes",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductBarcodes_TenantId",
                schema: "catalog",
                table: "ProductBarcodes",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductBarcodes_TenantId_Value",
                schema: "catalog",
                table: "ProductBarcodes",
                columns: new[] { "TenantId", "Value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductDirectCosts_ProductId_ValidTo",
                schema: "catalog",
                table: "ProductDirectCosts",
                columns: new[] { "ProductId", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductDirectCosts_TenantId",
                schema: "catalog",
                table: "ProductDirectCosts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductDirectCosts_TenantId_ProductId_ValidFrom",
                schema: "catalog",
                table: "ProductDirectCosts",
                columns: new[] { "TenantId", "ProductId", "ValidFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductPhotos_ProductId",
                schema: "catalog",
                table: "ProductPhotos",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductPhotos_TenantId",
                schema: "catalog",
                table: "ProductPhotos",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductPhotos_TenantId_ProductId_ContentHash",
                schema: "catalog",
                table: "ProductPhotos",
                columns: new[] { "TenantId", "ProductId", "ContentHash" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductPhotos_TenantId_ProductId_DisplayOrder_SizeVariant",
                schema: "catalog",
                table: "ProductPhotos",
                columns: new[] { "TenantId", "ProductId", "DisplayOrder", "SizeVariant" },
                unique: true,
                filter: "\"Status\" <> 3");

            migrationBuilder.CreateIndex(
                name: "IX_ProductPhotos_TenantId_ProductId_GroupId_SizeVariant",
                schema: "catalog",
                table: "ProductPhotos",
                columns: new[] { "TenantId", "ProductId", "GroupId", "SizeVariant" },
                unique: true,
                filter: "\"Status\" <> 3");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CreationSource",
                schema: "catalog",
                table: "Products",
                column: "CreationSource");

            migrationBuilder.CreateIndex(
                name: "IX_Products_Status",
                schema: "catalog",
                table: "Products",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Products_Status_DeletionRequestedAt",
                schema: "catalog",
                table: "Products",
                columns: new[] { "Status", "DeletionRequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_TenantId",
                schema: "catalog",
                table: "Products",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_TenantId_Code",
                schema: "catalog",
                table: "Products",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Products_TenantId_Sku",
                schema: "catalog",
                table: "Products",
                columns: new[] { "TenantId", "Sku" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductWorkRates_ProductId",
                schema: "catalog",
                table: "ProductWorkRates",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductWorkRates_Status",
                schema: "catalog",
                table: "ProductWorkRates",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ProductWorkRates_TenantId",
                schema: "catalog",
                table: "ProductWorkRates",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductWorkRates_TenantId_ProductId_ValidFrom",
                schema: "catalog",
                table: "ProductWorkRates",
                columns: new[] { "TenantId", "ProductId", "ValidFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductWorkRates_WorkRateId",
                schema: "catalog",
                table: "ProductWorkRates",
                column: "WorkRateId");

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_IsActive",
                schema: "catalog",
                table: "Suppliers",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_TenantId",
                schema: "catalog",
                table: "Suppliers",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_TenantId_Inn",
                schema: "catalog",
                table: "Suppliers",
                columns: new[] { "TenantId", "Inn" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkRates_IsActive",
                schema: "catalog",
                table: "WorkRates",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_WorkRates_TenantId",
                schema: "catalog",
                table: "WorkRates",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkRateVersions_IsActive",
                schema: "catalog",
                table: "WorkRateVersions",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_WorkRateVersions_TenantId",
                schema: "catalog",
                table: "WorkRateVersions",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkRateVersions_TenantId_WorkRateId_ValidFrom",
                schema: "catalog",
                table: "WorkRateVersions",
                columns: new[] { "TenantId", "WorkRateId", "ValidFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkRateVersions_WorkRateId",
                schema: "catalog",
                table: "WorkRateVersions",
                column: "WorkRateId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BomLines",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ChannelProductBarcodes",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ChannelProductPhotos",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ComponentPrices",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "NumberingSegments",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "PackingUnits",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ProductBarcodes",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ProductDirectCosts",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ProductPhotos",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ProductWorkRates",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "WorkRateVersions",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "ChannelProducts",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "Components",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "Suppliers",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "NumberingSchemes",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "NumberingSequences",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "WorkRates",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "Channels",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "Products",
                schema: "catalog");
        }
    }
}
