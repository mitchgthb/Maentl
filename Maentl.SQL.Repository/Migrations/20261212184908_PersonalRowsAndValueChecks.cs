using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class PersonalRowsAndValueChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every text in a list matches the pattern. Used by the checks on lists below.
            migrationBuilder.Sql("""
                CREATE FUNCTION app_all_match(items text[], pattern text) RETURNS boolean
                    LANGUAGE sql IMMUTABLE PARALLEL SAFE
                    AS $$ SELECT COALESCE(bool_and(i IS NOT NULL AND i ~ pattern), true) FROM unnest(items) AS i $$;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TimeEntries_TenantId_ApprovedByUserId",
                table: "TimeEntries",
                columns: new[] { "TenantId", "ApprovedByUserId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ActualMinutes",
                table: "TimeEntries",
                sql: "\"ActualMinutes\" BETWEEN 1 AND 1440");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Approved",
                table: "TimeEntries",
                sql: "(\"Status\" >= 2) = (\"ApprovedByUserId\" IS NOT NULL) AND (\"Status\" >= 2) = (\"ApprovedAt\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ApprovedByOther",
                table: "TimeEntries",
                sql: "\"ApprovedByUserId\" <> \"UserId\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ChargeBasis",
                table: "TimeEntries",
                sql: "\"ChargeBasis\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ChargedAmount",
                table: "TimeEntries",
                sql: "\"ChargedAmount\" BETWEEN 0 AND 9999999999.99 AND (\"IsBillable\" OR \"ChargedAmount\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Confirmed",
                table: "TimeEntries",
                sql: "(\"Status\" = 0) = (\"ConfirmedAt\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Description",
                table: "TimeEntries",
                sql: "\"Description\" !~ '[\\u0001-\\u0008\\u000B\\u000C\\u000E-\\u001F\\u007F]' AND \"Description\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_Status",
                table: "TimeEntries",
                sql: "\"Status\" IN (0, 1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_WorkDate",
                table: "TimeEntries",
                sql: "\"WorkDate\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tenants_BrowserDomains",
                table: "Tenants",
                sql: "cardinality(\"BrowserDomains\") <= 100 AND app_all_match(\"BrowserDomains\", '^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\\.)+[a-z]{2,63}$')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tenants_Name",
                table: "Tenants",
                sql: "btrim(\"Name\") <> '' AND \"Name\" !~ '[\\u0001-\\u001F\\u007F]' AND \"Name\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Teams_Name",
                table: "Teams",
                sql: "btrim(\"Name\") <> '' AND \"Name\" !~ '[\\u0001-\\u001F\\u007F]' AND \"Name\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Suggestions_Confidence",
                table: "Suggestions",
                sql: "\"Confidence\" BETWEEN 0 AND 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Suggestions_EndedAt",
                table: "Suggestions",
                sql: "\"EndedAt\" >= \"StartedAt\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Suggestions_Minutes",
                table: "Suggestions",
                sql: "\"Minutes\" BETWEEN 1 AND 1500");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Suggestions_Status",
                table: "Suggestions",
                sql: "\"Status\" IN (0, 1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Suggestions_SuggestedCharge",
                table: "Suggestions",
                sql: "\"SuggestedCharge\" BETWEEN 0 AND 9999999999.99");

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
                name: "CK_ServiceTypes_Name",
                table: "ServiceTypes",
                sql: "btrim(\"Name\") <> '' AND \"Name\" !~ '[\\u0001-\\u001F\\u007F]' AND \"Name\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ServiceTypes_StandardMinutes",
                table: "ServiceTypes",
                sql: "\"StandardMinutes\" BETWEEN 1 AND 10000");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dossiers_ChargeBasis",
                table: "Dossiers",
                sql: "\"ChargeBasis\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dossiers_Deadline",
                table: "Dossiers",
                sql: "\"Deadline\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dossiers_Notes",
                table: "Dossiers",
                sql: "\"Notes\" !~ '[\\u0001-\\u0008\\u000B\\u000C\\u000E-\\u001F\\u007F]' AND \"Notes\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dossiers_Status",
                table: "Dossiers",
                sql: "\"Status\" IN (0, 1, 2, 3, 4)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Dossiers_TaxYear",
                table: "Dossiers",
                sql: "\"TaxYear\" BETWEEN 2000 AND 2100");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Devices_Kind",
                table: "Devices",
                sql: "\"Kind\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Devices_Name",
                table: "Devices",
                sql: "btrim(\"Name\") <> '' AND \"Name\" !~ '[\\u0001-\\u001F\\u007F]' AND \"Name\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Devices_SecretHash",
                table: "Devices",
                sql: "\"SecretHash\" ~ '^[0-9a-f]{64}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DeviceEnrolmentCodes_CodeHash",
                table: "DeviceEnrolmentCodes",
                sql: "\"CodeHash\" ~ '^[0-9a-f]{64}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_ClientNumber",
                table: "Clients",
                sql: "\"ClientNumber\" ~ '^[A-Za-z0-9][A-Za-z0-9._/-]{0,49}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_EmailDomains",
                table: "Clients",
                sql: "cardinality(\"EmailDomains\") <= 50 AND app_all_match(\"EmailDomains\", '^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\\.)+[a-z]{2,63}$')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_FolderPatterns",
                table: "Clients",
                sql: "cardinality(\"FolderPatterns\") <= 50 AND app_all_match(\"FolderPatterns\", '^[^\\u0001-\\u001F\\u007F\\\\/:*?\"<>|]{3,100}$')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_KvkNumber",
                table: "Clients",
                sql: "\"KvkNumber\" ~ '^[0-9]{8}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_Name",
                table: "Clients",
                sql: "btrim(\"Name\") <> '' AND \"Name\" !~ '[\\u0001-\\u001F\\u007F]' AND \"Name\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Clients_VatNumber",
                table: "Clients",
                sql: "\"VatNumber\" ~ '^NL[0-9]{9}B[0-9]{2}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ClientContacts_Email",
                table: "ClientContacts",
                sql: "\"Email\" ~ '^[A-Za-z0-9._%+''-]{1,64}@([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\\.)+[A-Za-z]{2,63}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ClientContacts_Name",
                table: "ClientContacts",
                sql: "btrim(\"Name\") <> '' AND \"Name\" !~ '[\\u0001-\\u001F\\u007F]' AND \"Name\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ClientContacts_Phone",
                table: "ClientContacts",
                sql: "\"Phone\" ~ '^[+0-9 ()-]{6,30}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AuditEvents_Action",
                table: "AuditEvents",
                sql: "\"Action\" IN ('Created', 'Updated', 'Deleted')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AttributionMemories_Count",
                table: "AttributionMemories",
                sql: "\"Count\" >= 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AttributionMemories_KeyHash",
                table: "AttributionMemories",
                sql: "\"KeyHash\" ~ '^[0-9a-f]{64}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_DisplayName",
                table: "AspNetUsers",
                sql: "btrim(\"DisplayName\") <> '' AND \"DisplayName\" !~ '[\\u0001-\\u001F\\u007F]' AND \"DisplayName\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_Email",
                table: "AspNetUsers",
                sql: "\"Email\" IS NOT NULL AND \"Email\" ~ '^[A-Za-z0-9._%+''-]{1,64}@([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\\.)+[A-Za-z]{2,63}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_RolesKnown",
                table: "AspNetUsers",
                sql: "\"Roles\" <@ ARRAY[0, 1, 2, 3, 4]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ActivityEvents_ContentHash",
                table: "ActivityEvents",
                sql: "\"ContentHash\" ~ '^[0-9a-f]{64}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ActivityEvents_EndedAt",
                table: "ActivityEvents",
                sql: "\"EndedAt\" >= \"StartedAt\" AND \"EndedAt\" - \"StartedAt\" <= INTERVAL '24 hours 1 second'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ActivityEvents_Signals",
                table: "ActivityEvents",
                sql: "cardinality(\"Signals\") <= 20 AND app_all_match(\"Signals\", '^(client|kvk|vat|domain|email|name|dossier):[^\\s\\u0001-\\u001F\\u007F][^\\u0001-\\u001F\\u007F]{0,119}$')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ActivityEvents_Source",
                table: "ActivityEvents",
                sql: "\"Source\" IN (0, 1, 2, 3, 4, 5)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ActivityEvents_Text",
                table: "ActivityEvents",
                sql: "(\"App\" !~ '[\\u0001-\\u001F\\u007F]') AND (\"Title\" !~ '[\\u0001-\\u001F\\u007F]') AND (\"Reference\" !~ '[\\u0001-\\u001F\\u007F]')");

            migrationBuilder.AddForeignKey(
                name: "FK_TimeEntries_AspNetUsers_TenantId_ApprovedByUserId",
                table: "TimeEntries",
                columns: new[] { "TenantId", "ApprovedByUserId" },
                principalTable: "AspNetUsers",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            // Who the request works for: set by TenantConnectionInterceptor next to app.tenant_id.
            migrationBuilder.Sql("""
                CREATE FUNCTION app_current_user() RETURNS uuid LANGUAGE sql STABLE
                    AS $$ SELECT NULLIF(current_setting('app.user_id', true), '')::uuid $$;
                """);

            // Captured activity, suggestions and what the inbox learned: the owner's, and nobody else's.
            // RESTRICTIVE: comes on top of tenant_isolation, both must hold.
            foreach (var table in PersonalTables)
                migrationBuilder.Sql($"""
                    CREATE POLICY owner_only ON "{table}" AS RESTRICTIVE
                        USING ("UserId" = app_current_user())
                        WITH CHECK ("UserId" = app_current_user());
                    """);

            // Whose confirmed time the current user sees and may approve: the same rules as
            // BL.Access.TimeScope, held by the database as well. DatabaseRulesTests compares the two for a
            // whole firm. Roles: 1 = manager, 2 = partner (Enums.UserRole).
            migrationBuilder.Sql("""
                CREATE FUNCTION app_time_people() RETURNS TABLE (user_id uuid, can_see boolean, can_approve boolean)
                    LANGUAGE sql STABLE SET search_path = pg_catalog, public, pg_temp
                AS $$
                    WITH people AS (
                        SELECT u."Id" AS id, u."IsActive" AS active, 2 = ANY (u."Roles") AS partner, u."Roles" && ARRAY[1, 2] AS approver
                        FROM "AspNetUsers" u
                        WHERE u."TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                    ), me AS (
                        SELECT * FROM people WHERE id = app_current_user() AND active AND approver
                    ), leads AS (
                        SELECT m."TeamId" AS team, p.id, p.active
                        FROM "TeamMembers" m JOIN people p ON p.id = m."UserId"
                        WHERE m."IsLead" AND p.approver
                    ), members AS (
                        SELECT m."TeamId" AS team, m."UserId" AS id FROM "TeamMembers" m WHERE NOT m."IsLead"
                    ), facts AS (
                        SELECT p.id,
                            p.partner OR EXISTS (SELECT FROM leads l WHERE l.id = p.id) AS goes_up,
                            EXISTS (SELECT FROM members m JOIN leads l USING (team) WHERE m.id = p.id AND l.active) AS led,
                            EXISTS (SELECT FROM members m JOIN leads l USING (team) WHERE m.id = p.id AND l.id = app_current_user()) AS mine
                        FROM people p
                    )
                    SELECT f.id,
                        me.partner OR (f.mine AND f.id <> me.id),
                        f.id <> me.id AND CASE WHEN f.goes_up THEN me.partner ELSE f.mine OR (me.partner AND NOT f.led) END
                    FROM facts f CROSS JOIN me
                $$;
                """);

            // Time: your own, plus other people's once confirmed, if you may see them. You change only your
            // own drafts; the one thing anybody does to someone else's entry is approve it.
            migrationBuilder.Sql("""
                CREATE POLICY time_read ON "TimeEntries" AS RESTRICTIVE FOR SELECT
                    USING ("UserId" = app_current_user()
                        OR ("Status" <> 0 AND "UserId" IN (SELECT p.user_id FROM app_time_people() p WHERE p.can_see)));
                CREATE POLICY time_insert ON "TimeEntries" AS RESTRICTIVE FOR INSERT
                    WITH CHECK ("UserId" = app_current_user() AND "Status" IN (0, 1));
                CREATE POLICY time_update ON "TimeEntries" AS RESTRICTIVE FOR UPDATE
                    USING (("UserId" = app_current_user() AND "Status" = 0)
                        OR ("Status" = 1 AND "UserId" IN (SELECT p.user_id FROM app_time_people() p WHERE p.can_approve)))
                    WITH CHECK (("UserId" = app_current_user() AND "Status" IN (0, 1))
                        OR ("Status" = 2 AND "ApprovedByUserId" = app_current_user()
                            AND "UserId" IN (SELECT p.user_id FROM app_time_people() p WHERE p.can_approve)));
                CREATE POLICY time_delete ON "TimeEntries" AS RESTRICTIVE FOR DELETE
                    USING ("UserId" = app_current_user() AND "Status" = 0);
                """);

            // The existing guard, plus: approving changes nothing else about the entry.
            migrationBuilder.Sql("""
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
        }

        private static readonly string[] PersonalTables = ["ActivityEvents", "Suggestions", "AttributionMemories"];

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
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
                    RETURN NEW;
                END $$;
                DROP POLICY time_read ON "TimeEntries";
                DROP POLICY time_insert ON "TimeEntries";
                DROP POLICY time_update ON "TimeEntries";
                DROP POLICY time_delete ON "TimeEntries";
                DROP FUNCTION app_time_people();
                """);
            foreach (var table in PersonalTables)
                migrationBuilder.Sql($"DROP POLICY owner_only ON \"{table}\";");
            migrationBuilder.Sql("DROP FUNCTION app_current_user();");

            migrationBuilder.DropForeignKey(
                name: "FK_TimeEntries_AspNetUsers_TenantId_ApprovedByUserId",
                table: "TimeEntries");

            migrationBuilder.DropIndex(
                name: "IX_TimeEntries_TenantId_ApprovedByUserId",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ActualMinutes",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Approved",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ApprovedByOther",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ChargeBasis",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ChargedAmount",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Confirmed",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Description",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_Status",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_WorkDate",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tenants_BrowserDomains",
                table: "Tenants");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tenants_Name",
                table: "Tenants");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Teams_Name",
                table: "Teams");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Suggestions_Confidence",
                table: "Suggestions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Suggestions_EndedAt",
                table: "Suggestions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Suggestions_Minutes",
                table: "Suggestions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Suggestions_Status",
                table: "Suggestions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Suggestions_SuggestedCharge",
                table: "Suggestions");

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
                name: "CK_ServiceTypes_Name",
                table: "ServiceTypes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ServiceTypes_StandardMinutes",
                table: "ServiceTypes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dossiers_ChargeBasis",
                table: "Dossiers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dossiers_Deadline",
                table: "Dossiers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dossiers_Notes",
                table: "Dossiers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dossiers_Status",
                table: "Dossiers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Dossiers_TaxYear",
                table: "Dossiers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Devices_Kind",
                table: "Devices");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Devices_Name",
                table: "Devices");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Devices_SecretHash",
                table: "Devices");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DeviceEnrolmentCodes_CodeHash",
                table: "DeviceEnrolmentCodes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_ClientNumber",
                table: "Clients");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_EmailDomains",
                table: "Clients");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_FolderPatterns",
                table: "Clients");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_KvkNumber",
                table: "Clients");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_Name",
                table: "Clients");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Clients_VatNumber",
                table: "Clients");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ClientContacts_Email",
                table: "ClientContacts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ClientContacts_Name",
                table: "ClientContacts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ClientContacts_Phone",
                table: "ClientContacts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AuditEvents_Action",
                table: "AuditEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AttributionMemories_Count",
                table: "AttributionMemories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AttributionMemories_KeyHash",
                table: "AttributionMemories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_DisplayName",
                table: "AspNetUsers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_Email",
                table: "AspNetUsers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_RolesKnown",
                table: "AspNetUsers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ActivityEvents_ContentHash",
                table: "ActivityEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ActivityEvents_EndedAt",
                table: "ActivityEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ActivityEvents_Signals",
                table: "ActivityEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ActivityEvents_Source",
                table: "ActivityEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ActivityEvents_Text",
                table: "ActivityEvents");

            migrationBuilder.Sql("DROP FUNCTION app_all_match(text[], text);");
        }
    }
}
