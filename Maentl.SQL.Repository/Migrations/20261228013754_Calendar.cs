using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class Calendar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ForgottenAppointments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    KeyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ModifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ModifiedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForgottenAppointments", x => x.Id);
                    table.CheckConstraint("CK_ForgottenAppointments_KeyHash", "\"KeyHash\" ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_ForgottenAppointments_AspNetUsers_TenantId_UserId",
                        columns: x => new { x.TenantId, x.UserId },
                        principalTable: "AspNetUsers",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ForgottenAppointments_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ForgottenAppointments_TenantId_UserId_KeyHash",
                table: "ForgottenAppointments",
                columns: new[] { "TenantId", "UserId", "KeyHash" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE "ForgottenAppointments" ENABLE ROW LEVEL SECURITY;
                ALTER TABLE "ForgottenAppointments" FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON "ForgottenAppointments"
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                CREATE POLICY owner_only ON "ForgottenAppointments" AS RESTRICTIVE
                    USING ("UserId" = app_current_user())
                    WITH CHECK ("UserId" = app_current_user());
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ForgottenAppointments");
        }
    }
}
