using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class channel_product_status : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExternalStatus",
                schema: "catalog",
                table: "ChannelProducts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                schema: "catalog",
                table: "ChannelProducts",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Unknown");

            migrationBuilder.Sql(
                "UPDATE \"catalog\".\"ChannelProducts\" SET \"Status\" = 'Active' WHERE \"IsActive\" = TRUE;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExternalStatus",
                schema: "catalog",
                table: "ChannelProducts");

            migrationBuilder.DropColumn(
                name: "Status",
                schema: "catalog",
                table: "ChannelProducts");
        }
    }
}
