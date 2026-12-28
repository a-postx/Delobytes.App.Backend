using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddIssuerRequisitesAndDocumentAcceptances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActualAddress",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "BankAccount",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "BankName",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "Bik",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "CorrespondentAccount",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "DirectorName",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "Email",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "LegalNameShort",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "Phone",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.AddColumn<string>(
                name: "Ogrnip",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IssuerRequisites",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LegalForm = table.Column<int>(type: "integer", nullable: false),
                    LegalName = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    LegalNameShort = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Inn = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Kpp = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    Ogrn = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: true),
                    Ogrnip = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    LegalAddress = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ActualAddress = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DirectorName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    BankName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    BankAccount = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Bik = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                    CorrespondentAccount = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    VatRatePercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    ValidFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IssuerRequisites", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserLegalAcceptances",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OfferVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PrivacyPolicyVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserLegalAcceptances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserLegalAcceptances_Users_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_IssuerRequisites_ValidFrom",
                schema: "identity",
                table: "IssuerRequisites",
                column: "ValidFrom",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserLegalAcceptances_UserId",
                schema: "identity",
                table: "UserLegalAcceptances",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IssuerRequisites",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "UserLegalAcceptances",
                schema: "identity");

            migrationBuilder.DropColumn(
                name: "Ogrnip",
                schema: "identity",
                table: "Tenants");

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ActualAddress",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankAccount",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankName",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Bik",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CorrespondentAccount",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DirectorName",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Email",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegalNameShort",
                schema: "identity",
                table: "Tenants",
                type: "text",
                nullable: true);
        }
    }
}
