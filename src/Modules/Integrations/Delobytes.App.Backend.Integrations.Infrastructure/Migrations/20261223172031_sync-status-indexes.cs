using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Delobytes.App.Backend.Integrations.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class syncstatusindexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_ConnectionId_JobType_CreatedAt_Id",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "ConnectionId", "JobType", "CreatedAt", "Id" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_ConnectionId_JobType_SuccessCompletedAt",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "ConnectionId", "JobType", "CompletedAt" },
                descending: new[] { false, false, true },
                filter: "\"Status\" = 2");

            migrationBuilder.CreateIndex(
                name: "IX_JobRuns_TenantId_CreatedAt_Id",
                schema: "integrations",
                table: "JobRuns",
                columns: new[] { "TenantId", "CreatedAt", "Id" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_JobRuns_ConnectionId_JobType_CreatedAt_Id",
                schema: "integrations",
                table: "JobRuns");

            migrationBuilder.DropIndex(
                name: "IX_JobRuns_ConnectionId_JobType_SuccessCompletedAt",
                schema: "integrations",
                table: "JobRuns");

            migrationBuilder.DropIndex(
                name: "IX_JobRuns_TenantId_CreatedAt_Id",
                schema: "integrations",
                table: "JobRuns");
        }
    }
}
