using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class SessionsPasskeysAuditChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Hash",
                table: "AuditEvents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValueSql: "''");

            migrationBuilder.AddColumn<long>(
                name: "Seq",
                table: "AuditEvents",
                type: "bigint",
                nullable: false,
                defaultValueSql: "0");

            migrationBuilder.CreateTable(
                name: "AspNetUserPasskeys",
                columns: table => new
                {
                    CredentialId = table.Column<byte[]>(type: "bytea", maxLength: 1024, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Data = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserPasskeys", x => x.CredentialId);
                    table.CheckConstraint("CK_AspNetUserPasskeys_CredentialId", "octet_length(\"CredentialId\") BETWEEN 1 AND 1023");
                    table.CheckConstraint("CK_AspNetUserPasskeys_Name", "char_length(\"Data\" ->> 'Name') BETWEEN 1 AND 100");
                    table.ForeignKey(
                        name: "FK_AspNetUserPasskeys_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserSessions", x => x.Id);
                    table.CheckConstraint("CK_UserSessions_ExpiresAt", "\"ExpiresAt\" > \"CreatedAt\" AND \"ExpiresAt\" <= \"CreatedAt\" + INTERVAL '12 hours 1 minute'");
                    table.ForeignKey(
                        name: "FK_UserSessions_AspNetUsers_TenantId_UserId",
                        columns: x => new { x.TenantId, x.UserId },
                        principalTable: "AspNetUsers",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            // What a row's hash covers: everything in it, its number, and the hash of the row before it.
            // As a JSON array, so no two different rows can read the same. A change here breaks every
            // existing chain: add a new function for new rows instead.
            migrationBuilder.Sql("""
                CREATE FUNCTION audit_event_hash(e "AuditEvents", previous text) RETURNS text
                    LANGUAGE sql STABLE SET search_path = pg_catalog, public, pg_temp
                AS $$
                    SELECT encode(sha256(convert_to(jsonb_build_array(
                        previous, e."Seq", e."Id", e."TenantId", to_char(e."At" AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US'),
                        e."ActorUserId", e."ActorEmail", e."IpAddress", e."Action", e."EntityType", e."EntityId",
                        e."Before", e."After")::text, 'UTF8')), 'hex')
                $$;
                """);

            // Rows written before this migration get their place in the chain. From here on they are as
            // protected as new ones; what happened to them earlier cannot be proven.
            migrationBuilder.Sql("""
                ALTER TABLE "AuditEvents" NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE "AuditEvents" DISABLE TRIGGER audit_events_no_update;
                DO $$
                DECLARE
                    e "AuditEvents";
                    firm uuid;
                    previous text;
                    n bigint;
                BEGIN
                    FOR e IN SELECT * FROM "AuditEvents" ORDER BY "TenantId", "Id" LOOP
                        IF firm IS DISTINCT FROM e."TenantId" THEN
                            firm := e."TenantId"; previous := ''; n := 0;
                        END IF;
                        n := n + 1;
                        e."Seq" := n;
                        previous := audit_event_hash(e, previous);
                        UPDATE "AuditEvents" SET "Seq" = n, "Hash" = previous WHERE "Id" = e."Id";
                    END LOOP;
                END $$;
                ALTER TABLE "AuditEvents" ENABLE TRIGGER audit_events_no_update;
                ALTER TABLE "AuditEvents" FORCE ROW LEVEL SECURITY;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_TenantId_Seq",
                table: "AuditEvents",
                columns: new[] { "TenantId", "Seq" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AuditEvents_Hash",
                table: "AuditEvents",
                sql: "\"Hash\" ~ '^[0-9a-f]{64}$'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AuditEvents_Seq",
                table: "AuditEvents",
                sql: "\"Seq\" >= 1");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserPasskeys_UserId",
                table: "AspNetUserPasskeys",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_ExpiresAt",
                table: "UserSessions",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_TenantId_UserId",
                table: "UserSessions",
                columns: new[] { "TenantId", "UserId" });

            // New rows: the database numbers them, sets the time and works out the hash, whatever the
            // API sent. One writer per firm at a time, until its transaction ends, so there are no gaps.
            migrationBuilder.Sql("""
                CREATE FUNCTION audit_events_chain() RETURNS trigger LANGUAGE plpgsql
                    SET search_path = pg_catalog, public, pg_temp
                AS $$
                DECLARE
                    last_seq bigint;
                    last_hash text;
                BEGIN
                    PERFORM pg_advisory_xact_lock(hashtextextended('audit:' || NEW."TenantId"::text, 0));
                    SELECT a."Seq", a."Hash" INTO last_seq, last_hash
                        FROM "AuditEvents" a WHERE a."TenantId" = NEW."TenantId" ORDER BY a."Seq" DESC LIMIT 1;
                    NEW."At" := clock_timestamp();
                    NEW."Seq" := COALESCE(last_seq, 0) + 1;
                    NEW."Hash" := audit_event_hash(NEW, COALESCE(last_hash, ''));
                    RETURN NEW;
                END $$;
                CREATE TRIGGER audit_events_chain BEFORE INSERT ON "AuditEvents"
                    FOR EACH ROW EXECUTE FUNCTION audit_events_chain();

                -- Nobody writes an event in someone else's name.
                CREATE POLICY own_name ON "AuditEvents" AS RESTRICTIVE FOR INSERT
                    WITH CHECK ("ActorUserId" IS NOT DISTINCT FROM app_current_user());
                """);

            // The current firm's chain, worked out again from the rows themselves. "broken" is the
            // first number where a row is missing, added or changed; NULL when all is well.
            migrationBuilder.Sql("""
                CREATE FUNCTION app_audit_check() RETURNS TABLE (events bigint, broken bigint)
                    LANGUAGE sql STABLE SET search_path = pg_catalog, public, pg_temp
                AS $$
                    WITH chain AS (
                        SELECT a."Seq" AS seq, a."Hash" AS hash, row_number() OVER w AS n,
                            audit_event_hash(a, COALESCE(lag(a."Hash") OVER w, '')) AS expected
                        FROM "AuditEvents" a
                        WHERE a."TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                        WINDOW w AS (ORDER BY a."Seq")
                    )
                    SELECT count(*), min(n) FILTER (WHERE hash <> expected OR seq <> n) FROM chain
                $$;
                """);

            // The API may add to the log and read it. Until now only a trigger stopped the rest.
            // Whoever else got rights on the table through the default privileges loses them too.
            migrationBuilder.Sql("""
                DO $$
                DECLARE role name;
                BEGIN
                    FOR role IN
                        SELECT DISTINCT r.rolname FROM pg_class c
                        CROSS JOIN LATERAL aclexplode(c.relacl) acl JOIN pg_roles r ON r.oid = acl.grantee
                        WHERE c.oid = '"AuditEvents"'::regclass AND acl.grantee <> c.relowner
                    LOOP
                        EXECUTE format('REVOKE ALL ON "AuditEvents" FROM %I', role);
                        EXECUTE format('GRANT SELECT, INSERT ON "AuditEvents" TO %I', role);
                    END LOOP;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                DECLARE role name;
                BEGIN
                    FOR role IN
                        SELECT DISTINCT r.rolname FROM pg_class c
                        CROSS JOIN LATERAL aclexplode(c.relacl) acl JOIN pg_roles r ON r.oid = acl.grantee
                        WHERE c.oid = '"AuditEvents"'::regclass AND acl.grantee <> c.relowner
                    LOOP
                        EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON "AuditEvents" TO %I', role);
                    END LOOP;
                END $$;
                DROP FUNCTION app_audit_check();
                DROP POLICY own_name ON "AuditEvents";
                DROP TRIGGER audit_events_chain ON "AuditEvents";
                DROP FUNCTION audit_events_chain();
                DROP FUNCTION audit_event_hash("AuditEvents", text);
                """);

            migrationBuilder.DropTable(
                name: "AspNetUserPasskeys");

            migrationBuilder.DropTable(
                name: "UserSessions");

            migrationBuilder.DropIndex(
                name: "IX_AuditEvents_TenantId_Seq",
                table: "AuditEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AuditEvents_Hash",
                table: "AuditEvents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AuditEvents_Seq",
                table: "AuditEvents");

            migrationBuilder.DropColumn(
                name: "Hash",
                table: "AuditEvents");

            migrationBuilder.DropColumn(
                name: "Seq",
                table: "AuditEvents");
        }
    }
}
