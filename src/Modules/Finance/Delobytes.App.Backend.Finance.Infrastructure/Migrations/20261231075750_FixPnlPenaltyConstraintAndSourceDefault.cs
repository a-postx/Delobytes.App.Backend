using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Finance.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FixPnlPenaltyConstraintAndSourceDefault : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PnlEntries_LineOrOrder",
                schema: "finance",
                table: "PnlEntries");

            migrationBuilder.AlterColumn<string>(
                name: "PenaltySource",
                schema: "finance",
                table: "PnlLines",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Unknown",
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32);

            // The earlier migration added the column with an empty default, which is not a valid
            // ValueSource name. Repair rows written before this migration so EF can materialise them.
            migrationBuilder.Sql(
                """
                UPDATE finance."PnlLines"
                SET "PenaltySource" = 'Unknown'
                WHERE "PenaltySource" = ''
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_PnlEntries_LineOrOrder",
                schema: "finance",
                table: "PnlEntries",
                sql: "\"ExternalLineId\" IS NOT NULL OR \"ExternalOrderId\" IS NOT NULL OR \"Type\" = 'Penalty'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_PnlEntries_LineOrOrder",
                schema: "finance",
                table: "PnlEntries");

            migrationBuilder.AlterColumn<string>(
                name: "PenaltySource",
                schema: "finance",
                table: "PnlLines",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(32)",
                oldMaxLength: 32,
                oldDefaultValue: "Unknown");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PnlEntries_LineOrOrder",
                schema: "finance",
                table: "PnlEntries",
                sql: "\"ExternalLineId\" IS NOT NULL OR \"ExternalOrderId\" IS NOT NULL");
        }
    }
}
