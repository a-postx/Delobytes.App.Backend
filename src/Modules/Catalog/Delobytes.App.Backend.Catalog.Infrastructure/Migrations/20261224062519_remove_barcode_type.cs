using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class remove_barcode_type : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Type",
                schema: "catalog",
                table: "ProductBarcodes");

            migrationBuilder.DropColumn(
                name: "Type",
                schema: "catalog",
                table: "ChannelProductBarcodes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Type",
                schema: "catalog",
                table: "ProductBarcodes",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Type",
                schema: "catalog",
                table: "ChannelProductBarcodes",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);
        }
    }
}
