using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class ServicePrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ChargeBasis",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ServiceTypes_ChargeBasis",
                table: "ServiceTypes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ServiceTypes_FixedFee",
                table: "ServiceTypes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ServiceTypes_HourlyRate",
                table: "ServiceTypes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ServiceTypes_StandardMinutes",
                table: "ServiceTypes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dossiers_ChargeBasis",
                table: "Dossiers");

            migrationBuilder.CreateTable(
                name: "ServicePrices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ServiceTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    StandardMinutes = table.Column<int>(type: "integer", nullable: false),
                    HourlyRate = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    FixedFee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServicePrices", x => x.Id);
                    table.CheckConstraint("CK_ServicePrices_FixedFee", "\"FixedFee\" BETWEEN 0 AND 1000000");
                    table.CheckConstraint("CK_ServicePrices_HourlyRate", "\"HourlyRate\" BETWEEN 0 AND 10000");
                    table.CheckConstraint("CK_ServicePrices_StandardMinutes", "\"StandardMinutes\" BETWEEN 1 AND 10000");
                    table.CheckConstraint("CK_ServicePrices_ValidFrom", "\"ValidFrom\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'");
                    table.ForeignKey(
                        name: "FK_ServicePrices_ServiceTypes_TenantId_ServiceTypeId",
                        columns: x => new { x.TenantId, x.ServiceTypeId },
                        principalTable: "ServiceTypes",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ServicePrices_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ChargeBasis",
                table: "TimeEntries",
                sql: "\"ChargeBasis\" IN (0, 1, 2, 3, 4)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ServiceTypes_ChargeBasis",
                table: "ServiceTypes",
                sql: "\"ChargeBasis\" IN (0, 1, 2, 3, 4)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dossiers_ChargeBasis",
                table: "Dossiers",
                sql: "\"ChargeBasis\" IN (0, 1, 2, 3, 4)");

            migrationBuilder.CreateIndex(
                name: "IX_ServicePrices_TenantId_ServiceTypeId_ValidFrom",
                table: "ServicePrices",
                columns: new[] { "TenantId", "ServiceTypeId", "ValidFrom" },
                unique: true);

            // Every service keeps its price, as the one that holds from the beginning. The owner of the tables is held to
            // row-level security too (FORCE) and would see no rows here, so it is lifted for this step; should a
            // price be missed all the same, the migration stops before anything is dropped.
            migrationBuilder.Sql("""
                ALTER TABLE "ServiceTypes" NO FORCE ROW LEVEL SECURITY;
                INSERT INTO "ServicePrices" ("Id", "TenantId", "ServiceTypeId", "ValidFrom", "StandardMinutes", "HourlyRate", "FixedFee", "CreatedAt", "CreatedBy")
                SELECT gen_random_uuid(), "TenantId", "Id", DATE '2000-01-01', "StandardMinutes", "HourlyRate", "FixedFee", now(), 'migration'
                FROM "ServiceTypes";
                DO $$ BEGIN
                    IF (SELECT count(*) FROM "ServicePrices") <> (SELECT count(*) FROM "ServiceTypes") THEN
                        RAISE EXCEPTION 'Not every service got its price.';
                    END IF;
                END $$;
                ALTER TABLE "ServiceTypes" FORCE ROW LEVEL SECURITY;

                ALTER TABLE "ServicePrices" ENABLE ROW LEVEL SECURITY;
                ALTER TABLE "ServicePrices" FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON "ServicePrices"
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);

            migrationBuilder.DropColumn(
                name: "FixedFee",
                table: "ServiceTypes");

            migrationBuilder.DropColumn(
                name: "HourlyRate",
                table: "ServiceTypes");

            migrationBuilder.DropColumn(
                name: "StandardMinutes",
                table: "ServiceTypes");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Stops, and changes nothing, once one of the new charge bases is in use: the old version cannot charge them.
            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ChargeBasis",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ServiceTypes_ChargeBasis",
                table: "ServiceTypes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dossiers_ChargeBasis",
                table: "Dossiers");

            migrationBuilder.AddColumn<decimal>(
                name: "FixedFee",
                table: "ServiceTypes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "HourlyRate",
                table: "ServiceTypes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StandardMinutes",
                table: "ServiceTypes",
                type: "integer",
                nullable: false,
                defaultValue: 60);

            // Back to one price per service, today's. Earlier and planned prices are lost.
            migrationBuilder.Sql("""
                ALTER TABLE "ServiceTypes" NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE "ServicePrices" NO FORCE ROW LEVEL SECURITY;
                UPDATE "ServiceTypes" s
                SET "StandardMinutes" = p."StandardMinutes", "HourlyRate" = p."HourlyRate", "FixedFee" = p."FixedFee"
                FROM (SELECT DISTINCT ON ("ServiceTypeId") * FROM "ServicePrices" WHERE "ValidFrom" <= CURRENT_DATE
                      ORDER BY "ServiceTypeId", "ValidFrom" DESC) p
                WHERE p."ServiceTypeId" = s."Id";
                ALTER TABLE "ServiceTypes" FORCE ROW LEVEL SECURITY;
                ALTER TABLE "ServiceTypes" ALTER COLUMN "StandardMinutes" DROP DEFAULT;
                """);

            migrationBuilder.DropTable(
                name: "ServicePrices");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ChargeBasis",
                table: "TimeEntries",
                sql: "\"ChargeBasis\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ServiceTypes_ChargeBasis",
                table: "ServiceTypes",
                sql: "\"ChargeBasis\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ServiceTypes_FixedFee",
                table: "ServiceTypes",
                sql: "\"FixedFee\" BETWEEN 0 AND 1000000");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ServiceTypes_HourlyRate",
                table: "ServiceTypes",
                sql: "\"HourlyRate\" BETWEEN 0 AND 10000");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ServiceTypes_StandardMinutes",
                table: "ServiceTypes",
                sql: "\"StandardMinutes\" BETWEEN 1 AND 10000");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dossiers_ChargeBasis",
                table: "Dossiers",
                sql: "\"ChargeBasis\" IN (0, 1)");
        }
    }
}
