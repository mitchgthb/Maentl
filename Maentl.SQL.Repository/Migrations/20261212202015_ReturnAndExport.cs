using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class ReturnAndExport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Approved",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Confirmed",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Status",
                table: "TimeEntries");

            migrationBuilder.AddColumn<Guid>(
                name: "ExportId",
                table: "TimeEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReturnNote",
                table: "TimeEntries",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReturnedAt",
                table: "TimeEntries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReturnedByUserId",
                table: "TimeEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TimeEntries_TenantId_ReturnedByUserId",
                table: "TimeEntries",
                columns: new[] { "TenantId", "ReturnedByUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_TimeEntries_TenantId_Status_WorkDate",
                table: "TimeEntries",
                columns: new[] { "TenantId", "Status", "WorkDate" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Approved",
                table: "TimeEntries",
                sql: "(\"Status\" IN (2, 3)) = (\"ApprovedByUserId\" IS NOT NULL) AND (\"Status\" IN (2, 3)) = (\"ApprovedAt\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Confirmed",
                table: "TimeEntries",
                sql: "(\"Status\" IN (0, 4)) = (\"ConfirmedAt\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Exported",
                table: "TimeEntries",
                sql: "(\"Status\" = 3) = (\"ExportId\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Returned",
                table: "TimeEntries",
                sql: "num_nonnulls(\"ReturnNote\", \"ReturnedByUserId\", \"ReturnedAt\") = CASE WHEN \"ReturnedAt\" IS NULL THEN 0 ELSE 3 END AND (\"Status\" <> 4 OR \"ReturnedAt\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ReturnedByOther",
                table: "TimeEntries",
                sql: "\"ReturnedByUserId\" <> \"UserId\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ReturnNote",
                table: "TimeEntries",
                sql: "btrim(\"ReturnNote\") <> '' AND \"ReturnNote\" !~ '[\\u0001-\\u0008\\u000B\\u000C\\u000E-\\u001F\\u007F]' AND \"ReturnNote\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Status",
                table: "TimeEntries",
                sql: "\"Status\" IN (0, 1, 2, 3, 4)");

            migrationBuilder.AddForeignKey(
                name: "FK_TimeEntries_AspNetUsers_TenantId_ReturnedByUserId",
                table: "TimeEntries",
                columns: new[] { "TenantId", "ReturnedByUserId" },
                principalTable: "AspNetUsers",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            // Where an entry may go: draft -> confirmed -> approved -> exported, and confirmed -> returned ->
            // draft or confirmed. What was confirmed stays as it is in every status from there on,
            // also for the person it belongs to; a returned entry opens again only by leaving that status.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION time_entries_guard() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    recorded boolean;
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD."Status" NOT IN (0, 4) THEN
                            RAISE EXCEPTION 'Confirmed time entries cannot be deleted.' USING ERRCODE = 'check_violation';
                        END IF;
                        RETURN OLD;
                    END IF;

                    IF NEW."Status" <> OLD."Status"
                       AND (OLD."Status", NEW."Status") NOT IN ((0, 1), (1, 2), (2, 3), (1, 4), (4, 0), (4, 1)) THEN
                        RAISE EXCEPTION 'A time entry cannot go from this status to that one.' USING ERRCODE = 'check_violation';
                    END IF;
                    IF NEW."UserId" IS DISTINCT FROM OLD."UserId" OR NEW."TenantId" IS DISTINCT FROM OLD."TenantId" THEN
                        RAISE EXCEPTION 'A time entry stays with its owner.' USING ERRCODE = 'check_violation';
                    END IF;

                    recorded := NEW."ActualMinutes" IS DISTINCT FROM OLD."ActualMinutes"
                        OR NEW."WorkDate" IS DISTINCT FROM OLD."WorkDate"
                        OR NEW."DossierId" IS DISTINCT FROM OLD."DossierId"
                        OR NEW."ServiceTypeId" IS DISTINCT FROM OLD."ServiceTypeId"
                        OR NEW."ChargeBasis" IS DISTINCT FROM OLD."ChargeBasis"
                        OR NEW."ChargedAmount" IS DISTINCT FROM OLD."ChargedAmount"
                        OR NEW."IsBillable" IS DISTINCT FROM OLD."IsBillable"
                        OR NEW."Description" IS DISTINCT FROM OLD."Description"
                        OR NEW."SuggestionId" IS DISTINCT FROM OLD."SuggestionId";
                    IF recorded AND (OLD."Status" IN (1, 2, 3) OR NEW."Status" = 4 OR app_current_user() <> OLD."UserId") THEN
                        RAISE EXCEPTION 'Confirmed time entries cannot be changed.' USING ERRCODE = 'check_violation';
                    END IF;
                    IF OLD."Status" IN (1, 2, 3) AND NEW."Status" <> 4 AND NEW."ConfirmedAt" IS DISTINCT FROM OLD."ConfirmedAt" THEN
                        RAISE EXCEPTION 'Confirmed time entries cannot be changed.' USING ERRCODE = 'check_violation';
                    END IF;
                    IF OLD."Status" IN (2, 3) AND (NEW."ApprovedByUserId" IS DISTINCT FROM OLD."ApprovedByUserId"
                                                   OR NEW."ApprovedAt" IS DISTINCT FROM OLD."ApprovedAt") THEN
                        RAISE EXCEPTION 'An approval cannot be changed.' USING ERRCODE = 'check_violation';
                    END IF;
                    IF NOT (OLD."Status" = 1 AND NEW."Status" = 4) AND (
                           NEW."ReturnNote" IS DISTINCT FROM OLD."ReturnNote"
                        OR NEW."ReturnedByUserId" IS DISTINCT FROM OLD."ReturnedByUserId"
                        OR NEW."ReturnedAt" IS DISTINCT FROM OLD."ReturnedAt") THEN
                        RAISE EXCEPTION 'A note comes only with returning the entry.' USING ERRCODE = 'check_violation';
                    END IF;
                    IF OLD."Status" = 3 AND NEW."ExportId" IS DISTINCT FROM OLD."ExportId" THEN
                        RAISE EXCEPTION 'An export cannot be changed.' USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE FUNCTION app_is_partner() RETURNS boolean LANGUAGE sql STABLE SET search_path = pg_catalog, public, pg_temp
                AS $$
                    SELECT EXISTS (
                        SELECT FROM "AspNetUsers" u
                        WHERE u."Id" = app_current_user() AND u."IsActive" AND 2 = ANY (u."Roles")
                          AND u."TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                $$;

                DROP POLICY time_insert ON "TimeEntries";
                CREATE POLICY time_insert ON "TimeEntries" AS RESTRICTIVE FOR INSERT
                    WITH CHECK ("UserId" = app_current_user() AND "Status" IN (0, 1) AND "ReturnedAt" IS NULL);
                DROP POLICY time_update ON "TimeEntries";
                CREATE POLICY time_update ON "TimeEntries" AS RESTRICTIVE FOR UPDATE
                    USING (("UserId" = app_current_user() AND "Status" IN (0, 4))
                        OR ("Status" = 1 AND "UserId" IN (SELECT p.user_id FROM app_time_people() p WHERE p.can_approve))
                        OR ("Status" = 2 AND (SELECT app_is_partner())))
                    WITH CHECK (("UserId" = app_current_user() AND "Status" IN (0, 1))
                        OR ("Status" = 2 AND "ApprovedByUserId" = app_current_user()
                            AND "UserId" IN (SELECT p.user_id FROM app_time_people() p WHERE p.can_approve))
                        OR ("Status" = 4 AND "ReturnedByUserId" = app_current_user()
                            AND "UserId" IN (SELECT p.user_id FROM app_time_people() p WHERE p.can_approve))
                        OR ("Status" = 3 AND (SELECT app_is_partner())));
                DROP POLICY time_delete ON "TimeEntries";
                CREATE POLICY time_delete ON "TimeEntries" AS RESTRICTIVE FOR DELETE
                    USING ("UserId" = app_current_user() AND "Status" IN (0, 4));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A returned entry becomes the draft it would have been; an exported one is approved again.
            migrationBuilder.Sql("""
                DROP POLICY time_insert ON "TimeEntries";
                CREATE POLICY time_insert ON "TimeEntries" AS RESTRICTIVE FOR INSERT
                    WITH CHECK ("UserId" = app_current_user() AND "Status" IN (0, 1));
                DROP POLICY time_update ON "TimeEntries";
                CREATE POLICY time_update ON "TimeEntries" AS RESTRICTIVE FOR UPDATE
                    USING (("UserId" = app_current_user() AND "Status" = 0)
                        OR ("Status" = 1 AND "UserId" IN (SELECT p.user_id FROM app_time_people() p WHERE p.can_approve)))
                    WITH CHECK (("UserId" = app_current_user() AND "Status" IN (0, 1))
                        OR ("Status" = 2 AND "ApprovedByUserId" = app_current_user()
                            AND "UserId" IN (SELECT p.user_id FROM app_time_people() p WHERE p.can_approve)));
                DROP POLICY time_delete ON "TimeEntries";
                CREATE POLICY time_delete ON "TimeEntries" AS RESTRICTIVE FOR DELETE
                    USING ("UserId" = app_current_user() AND "Status" = 0);
                DROP FUNCTION app_is_partner();

                ALTER TABLE "TimeEntries" DISABLE TRIGGER time_entries_guard;
                ALTER TABLE "TimeEntries" NO FORCE ROW LEVEL SECURITY;
                UPDATE "TimeEntries" SET "Status" = 0 WHERE "Status" = 4;
                ALTER TABLE "TimeEntries" FORCE ROW LEVEL SECURITY;
                ALTER TABLE "TimeEntries" ENABLE TRIGGER time_entries_guard;

                CREATE OR REPLACE FUNCTION time_entries_guard() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD."Status" <> 0 THEN
                            RAISE EXCEPTION 'Confirmed time entries cannot be deleted.' USING ERRCODE = 'check_violation';
                        END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD."Status" <> 0 AND (
                           NEW."ActualMinutes" IS DISTINCT FROM OLD."ActualMinutes"
                        OR NEW."WorkDate" IS DISTINCT FROM OLD."WorkDate"
                        OR NEW."UserId" IS DISTINCT FROM OLD."UserId"
                        OR NEW."DossierId" IS DISTINCT FROM OLD."DossierId"
                        OR NEW."TenantId" IS DISTINCT FROM OLD."TenantId"
                        OR NEW."Status" < OLD."Status") THEN
                        RAISE EXCEPTION 'Confirmed time entries cannot be changed.' USING ERRCODE = 'check_violation';
                    END IF;
                    IF app_current_user() <> OLD."UserId" AND (
                           NEW."ServiceTypeId" IS DISTINCT FROM OLD."ServiceTypeId"
                        OR NEW."ChargeBasis" IS DISTINCT FROM OLD."ChargeBasis"
                        OR NEW."ChargedAmount" IS DISTINCT FROM OLD."ChargedAmount"
                        OR NEW."IsBillable" IS DISTINCT FROM OLD."IsBillable"
                        OR NEW."Description" IS DISTINCT FROM OLD."Description"
                        OR NEW."SuggestionId" IS DISTINCT FROM OLD."SuggestionId"
                        OR NEW."ConfirmedAt" IS DISTINCT FROM OLD."ConfirmedAt") THEN
                        RAISE EXCEPTION 'Approving does not change the entry.' USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NEW;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_TimeEntries_AspNetUsers_TenantId_ReturnedByUserId",
                table: "TimeEntries");

            migrationBuilder.DropIndex(
                name: "IX_TimeEntries_TenantId_ReturnedByUserId",
                table: "TimeEntries");

            migrationBuilder.DropIndex(
                name: "IX_TimeEntries_TenantId_Status_WorkDate",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Approved",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Confirmed",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Exported",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Returned",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ReturnedByOther",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ReturnNote",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Status",
                table: "TimeEntries");

            migrationBuilder.DropColumn(
                name: "ExportId",
                table: "TimeEntries");

            migrationBuilder.DropColumn(
                name: "ReturnNote",
                table: "TimeEntries");

            migrationBuilder.DropColumn(
                name: "ReturnedAt",
                table: "TimeEntries");

            migrationBuilder.DropColumn(
                name: "ReturnedByUserId",
                table: "TimeEntries");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Approved",
                table: "TimeEntries",
                sql: "(\"Status\" >= 2) = (\"ApprovedByUserId\" IS NOT NULL) AND (\"Status\" >= 2) = (\"ApprovedAt\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Confirmed",
                table: "TimeEntries",
                sql: "(\"Status\" = 0) = (\"ConfirmedAt\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Status",
                table: "TimeEntries",
                sql: "\"Status\" IN (0, 1, 2, 3)");
        }
    }
}
