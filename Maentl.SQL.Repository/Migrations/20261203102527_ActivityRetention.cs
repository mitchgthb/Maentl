using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class ActivityRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ActivityRetentionDays",
                table: "Tenants",
                type: "integer",
                nullable: false,
                defaultValue: 60); // existing firms get the default (RetentionLimits.DefaultDays), never 0

            // Same bounds as RetentionLimits, so no path around the API can set a nonsense period.
            migrationBuilder.Sql("""
                ALTER TABLE "Tenants" ADD CONSTRAINT "CK_Tenants_ActivityRetentionDays"
                    CHECK ("ActivityRetentionDays" BETWEEN 7 AND 365);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityEvents_TenantId_StartedAt",
                table: "ActivityEvents",
                columns: new[] { "TenantId", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ActivityEvents_TenantId_StartedAt",
                table: "ActivityEvents");

            migrationBuilder.Sql("""ALTER TABLE "Tenants" DROP CONSTRAINT "CK_Tenants_ActivityRetentionDays";""");

            migrationBuilder.DropColumn(
                name: "ActivityRetentionDays",
                table: "Tenants");
        }
    }
}
