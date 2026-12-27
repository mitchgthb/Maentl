using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class Microsoft365 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MicrosoftDirectories",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    DirectoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    SwitchedOnAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MicrosoftDirectories", x => x.TenantId);
                    table.UniqueConstraint("AK_MicrosoftDirectories_TenantId_DirectoryId", x => new { x.TenantId, x.DirectoryId });
                    table.CheckConstraint("CK_MicrosoftDirectories_DirectoryId", "\"DirectoryId\" NOT IN ('00000000-0000-0000-0000-000000000000', '9188040d-6c67-4c5b-b112-36a304b66dad')");
                    table.ForeignKey(
                        name: "FK_MicrosoftDirectories_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MicrosoftConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    DirectoryId = table.Column<Guid>(type: "uuid", nullable: false),
                    MicrosoftUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Tokens = table.Column<string>(type: "text", nullable: false),
                    ReconnectNeeded = table.Column<bool>(type: "boolean", nullable: false),
                    ConnectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MicrosoftConnections", x => x.Id);
                    table.CheckConstraint("CK_MicrosoftConnections_AccountName", "btrim(\"AccountName\") <> '' AND \"AccountName\" !~ '[\\u0001-\\u001F\\u007F]' AND \"AccountName\" !~ '[\\u200B-\\u200F\\u202A-\\u202E\\u2060-\\u2069\\uFEFF]'");
                    table.CheckConstraint("CK_MicrosoftConnections_Tokens", "char_length(\"Tokens\") <= 200000 AND \"Tokens\" ~ '^CfDJ8[A-Za-z0-9_-]+$'");
                    table.ForeignKey(
                        name: "FK_MicrosoftConnections_AspNetUsers_TenantId_UserId",
                        columns: x => new { x.TenantId, x.UserId },
                        principalTable: "AspNetUsers",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MicrosoftConnections_MicrosoftDirectories_TenantId_Director~",
                        columns: x => new { x.TenantId, x.DirectoryId },
                        principalTable: "MicrosoftDirectories",
                        principalColumns: new[] { "TenantId", "DirectoryId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MicrosoftConnections_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MicrosoftConnections_TenantId_DirectoryId",
                table: "MicrosoftConnections",
                columns: new[] { "TenantId", "DirectoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_MicrosoftConnections_TenantId_MicrosoftUserId",
                table: "MicrosoftConnections",
                columns: new[] { "TenantId", "MicrosoftUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MicrosoftConnections_TenantId_UserId",
                table: "MicrosoftConnections",
                columns: new[] { "TenantId", "UserId" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE "MicrosoftDirectories" ENABLE ROW LEVEL SECURITY;
                ALTER TABLE "MicrosoftDirectories" FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON "MicrosoftDirectories"
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);

                ALTER TABLE "MicrosoftConnections" ENABLE ROW LEVEL SECURITY;
                ALTER TABLE "MicrosoftConnections" FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON "MicrosoftConnections"
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                CREATE POLICY owner_only ON "MicrosoftConnections" AS RESTRICTIVE
                    USING ("UserId" = app_current_user())
                    WITH CHECK ("UserId" = app_current_user());

                -- Who is deactivated, or only configures the firm from now on, has no connection any more. Whoever
                -- makes that change cannot reach the row, so the database deletes it as its owner, in the same transaction.
                CREATE FUNCTION microsoft_connection_ends() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    tenant text := coalesce(current_setting('app.tenant_id', true), '');
                    person text := coalesce(current_setting('app.user_id', true), '');
                BEGIN
                    PERFORM set_config('app.tenant_id', NEW."TenantId"::text, true), set_config('app.user_id', NEW."Id"::text, true);
                    DELETE FROM "MicrosoftConnections" WHERE "TenantId" = NEW."TenantId" AND "UserId" = NEW."Id";
                    PERFORM set_config('app.tenant_id', tenant, true), set_config('app.user_id', person, true);
                    RETURN NULL;
                END $$;
                CREATE TRIGGER microsoft_connection_ends AFTER UPDATE OF "IsActive", "Roles" ON "AspNetUsers"
                    FOR EACH ROW WHEN (NOT NEW."IsActive" OR NOT NEW."Roles" && ARRAY[0, 1, 2, 3])
                    EXECUTE FUNCTION microsoft_connection_ends();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER microsoft_connection_ends ON "AspNetUsers";
                DROP FUNCTION microsoft_connection_ends();
                """);

            migrationBuilder.DropTable(
                name: "MicrosoftConnections");

            migrationBuilder.DropTable(
                name: "MicrosoftDirectories");
        }
    }
}
