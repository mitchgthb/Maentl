using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class FeeOncePerDossier : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FeeOncePerDossier",
                table: "ServiceTypes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_TimeEntries_TenantId_Id",
                table: "TimeEntries",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.CreateTable(
                name: "FeeUses",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    TimeEntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    DossierId = table.Column<Guid>(type: "uuid", nullable: false),
                    ServiceTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Minutes = table.Column<int>(type: "integer", nullable: false),
                    HasFee = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeeUses", x => new { x.TenantId, x.TimeEntryId });
                    table.CheckConstraint("CK_FeeUses_Minutes", "\"Minutes\" BETWEEN 1 AND 1440");
                    table.ForeignKey(
                        name: "FK_FeeUses_Dossiers_TenantId_DossierId",
                        columns: x => new { x.TenantId, x.DossierId },
                        principalTable: "Dossiers",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FeeUses_ServiceTypes_TenantId_ServiceTypeId",
                        columns: x => new { x.TenantId, x.ServiceTypeId },
                        principalTable: "ServiceTypes",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FeeUses_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FeeUses_TimeEntries_TenantId_TimeEntryId",
                        columns: x => new { x.TenantId, x.TimeEntryId },
                        principalTable: "TimeEntries",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FeeUses_TenantId_DossierId_ServiceTypeId",
                table: "FeeUses",
                columns: new[] { "TenantId", "DossierId", "ServiceTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_FeeUses_TenantId_ServiceTypeId",
                table: "FeeUses",
                columns: new[] { "TenantId", "ServiceTypeId" });

            // Time that was confirmed before counts too, so a fee it carries is not charged again once a firm switches
            // this on. NO FORCE: the owner of the table would see no rows (see the migration ServicePrices).
            migrationBuilder.Sql("""
                ALTER TABLE "TimeEntries" NO FORCE ROW LEVEL SECURITY;
                INSERT INTO "FeeUses" ("TenantId", "TimeEntryId", "DossierId", "ServiceTypeId", "Minutes", "HasFee")
                SELECT "TenantId", "Id", "DossierId", "ServiceTypeId", "ActualMinutes", true
                FROM "TimeEntries"
                WHERE "Status" <> 0 AND "IsBillable" AND "ChargeBasis" IN (1, 2, 3)
                  AND "DossierId" IS NOT NULL AND "ServiceTypeId" IS NOT NULL AND "ChargedAmount" IS NOT NULL;
                ALTER TABLE "TimeEntries" FORCE ROW LEVEL SECURITY;

                ALTER TABLE "FeeUses" ENABLE ROW LEVEL SECURITY;
                ALTER TABLE "FeeUses" FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON "FeeUses"
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                -- The firm reads it; only the owner of the time entry writes it, and nobody changes it.
                CREATE POLICY fee_insert ON "FeeUses" AS RESTRICTIVE FOR INSERT
                    WITH CHECK (EXISTS (SELECT FROM "TimeEntries" t WHERE t."Id" = "TimeEntryId" AND t."UserId" = app_current_user()));
                CREATE POLICY fee_update ON "FeeUses" AS RESTRICTIVE FOR UPDATE USING (false);
                CREATE POLICY fee_delete ON "FeeUses" AS RESTRICTIVE FOR DELETE
                    USING (EXISTS (SELECT FROM "TimeEntries" t WHERE t."Id" = "TimeEntryId" AND t."UserId" = app_current_user()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FeeUses");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_TimeEntries_TenantId_Id",
                table: "TimeEntries");

            migrationBuilder.DropColumn(
                name: "FeeOncePerDossier",
                table: "ServiceTypes");
        }
    }
}
