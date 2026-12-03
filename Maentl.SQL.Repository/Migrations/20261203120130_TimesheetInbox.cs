using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class TimesheetInbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TimeEntries_TenantId_SuggestionId",
                table: "TimeEntries");

            migrationBuilder.AddColumn<bool>(
                name: "EditedByUser",
                table: "Suggestions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_TimeEntries_TenantId_SuggestionId",
                table: "TimeEntries",
                columns: new[] { "TenantId", "SuggestionId" },
                unique: true,
                filter: "\"SuggestionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Suggestions_TenantId_UserId_StartedAt",
                table: "Suggestions",
                columns: new[] { "TenantId", "UserId", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TimeEntries_TenantId_SuggestionId",
                table: "TimeEntries");

            migrationBuilder.DropIndex(
                name: "IX_Suggestions_TenantId_UserId_StartedAt",
                table: "Suggestions");

            migrationBuilder.DropColumn(
                name: "EditedByUser",
                table: "Suggestions");

            migrationBuilder.CreateIndex(
                name: "IX_TimeEntries_TenantId_SuggestionId",
                table: "TimeEntries",
                columns: new[] { "TenantId", "SuggestionId" });
        }
    }
}
