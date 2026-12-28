using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class PilotReport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "PilotReportFrom",
                table: "Tenants",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ReportWeeks",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Monday = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    People = table.Column<int>(type: "integer", nullable: false),
                    Unchanged = table.Column<int>(type: "integer", nullable: false),
                    TimeChanged = table.Column<int>(type: "integer", nullable: false),
                    DossierMissing = table.Column<int>(type: "integer", nullable: false),
                    DossierChanged = table.Column<int>(type: "integer", nullable: false),
                    ClientMissing = table.Column<int>(type: "integer", nullable: false),
                    ClientChanged = table.Column<int>(type: "integer", nullable: false),
                    Split = table.Column<int>(type: "integer", nullable: false),
                    NotWork = table.Column<int>(type: "integer", nullable: false),
                    SuggestedMinutes = table.Column<int>(type: "integer", nullable: false),
                    BookedMinutes = table.Column<int>(type: "integer", nullable: false),
                    CorrectedMinutes = table.Column<int>(type: "integer", nullable: false),
                    NoClientMinutes = table.Column<int>(type: "integer", nullable: false),
                    Open = table.Column<int>(type: "integer", nullable: false),
                    Days = table.Column<int>(type: "integer", nullable: false),
                    DaysFinished = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReportWeeks", x => new { x.TenantId, x.Monday, x.Source });
                    table.CheckConstraint("CK_ReportWeeks_Counts", "LEAST(\"Unchanged\", \"TimeChanged\", \"DossierMissing\", \"DossierChanged\", \"ClientMissing\", \"ClientChanged\", \"Split\", \"NotWork\", \"SuggestedMinutes\", \"BookedMinutes\", \"CorrectedMinutes\", \"NoClientMinutes\", \"Open\", \"Days\", \"DaysFinished\") >= 0 AND \"DaysFinished\" <= \"Days\"");
                    table.CheckConstraint("CK_ReportWeeks_Monday", "\"Monday\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31' AND EXTRACT(ISODOW FROM \"Monday\") = 1");
                    table.CheckConstraint("CK_ReportWeeks_People", "\"People\" >= 5 OR (\"People\" = 0 AND \"Source\" = 0 AND GREATEST(\"Unchanged\", \"TimeChanged\", \"DossierMissing\", \"DossierChanged\", \"ClientMissing\", \"ClientChanged\", \"Split\", \"NotWork\", \"SuggestedMinutes\", \"BookedMinutes\", \"CorrectedMinutes\", \"NoClientMinutes\", \"Open\", \"Days\", \"DaysFinished\") = 0)");
                    table.CheckConstraint("CK_ReportWeeks_Source", "\"Source\" IN (0, 1, 2, 3, 4, 5)");
                    table.ForeignKey(
                        name: "FK_ReportWeeks_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                ALTER TABLE "ReportWeeks" ENABLE ROW LEVEL SECURITY;
                ALTER TABLE "ReportWeeks" FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON "ReportWeeks"
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                -- Only the nightly job counts, working for the firm and for nobody in particular; a count never changes.
                CREATE POLICY report_insert ON "ReportWeeks" AS RESTRICTIVE FOR INSERT WITH CHECK (app_current_user() IS NULL);
                CREATE POLICY report_update ON "ReportWeeks" AS RESTRICTIVE FOR UPDATE USING (false);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReportWeeks");

            migrationBuilder.DropColumn(
                name: "PilotReportFrom",
                table: "Tenants");
        }
    }
}
