using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class ExcludedApps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "ExcludedApps",
                table: "Tenants",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'"); // firms that exist already start with an empty list

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tenants_ExcludedApps",
                table: "Tenants",
                sql: "cardinality(\"ExcludedApps\") <= 100 AND app_all_match(\"ExcludedApps\", '^[^\\s\\u0001-\\u001F\\u007F\\\\/:*?\"<>|,;]([^\\u0001-\\u001F\\u007F\\\\/:*?\"<>|,;]{0,98}[^\\s\\u0001-\\u001F\\u007F\\\\/:*?\"<>|,;])?$')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Tenants_ExcludedApps",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "ExcludedApps",
                table: "Tenants");
        }
    }
}
