using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class PartnerSelfApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ApprovedByOther",
                table: "TimeEntries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TimeEntries_ReturnedByOther",
                table: "TimeEntries");

            migrationBuilder.AddColumn<bool>(
                name: "PartnerSelfApproval",
                table: "Tenants",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // The same rule as BL.Access.TimeScope: the only active partner approves their own time, if the firm turned that on.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION app_time_people() RETURNS TABLE (user_id uuid, can_see boolean, can_approve boolean)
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
                        CASE
                            WHEN f.id = me.id THEN me.partner
                                AND EXISTS (SELECT FROM "Tenants" t WHERE t."Id" = NULLIF(current_setting('app.tenant_id', true), '')::uuid AND t."PartnerSelfApproval")
                                AND NOT EXISTS (SELECT FROM people o WHERE o.partner AND o.active AND o.id <> me.id)
                            WHEN f.goes_up THEN me.partner
                            ELSE f.mine OR (me.partner AND NOT f.led)
                        END
                    FROM facts f CROSS JOIN me
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // As it was: never your own time.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION app_time_people() RETURNS TABLE (user_id uuid, can_see boolean, can_approve boolean)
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

            migrationBuilder.DropColumn(
                name: "PartnerSelfApproval",
                table: "Tenants");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ApprovedByOther",
                table: "TimeEntries",
                sql: "\"ApprovedByUserId\" <> \"UserId\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TimeEntries_ReturnedByOther",
                table: "TimeEntries",
                sql: "\"ReturnedByUserId\" <> \"UserId\"");
        }
    }
}
