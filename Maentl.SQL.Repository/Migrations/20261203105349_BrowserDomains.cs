using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Maentl.SQL.Repository.Migrations
{
    /// <inheritdoc />
    public partial class BrowserDomains : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "BrowserDomains",
                table: "Tenants",
                type: "text[]",
                nullable: false,
                // Existing firms start with the same list as new ones (BrowserDefaults.Domains).
                defaultValueSql: "ARRAY['afasonline.com','belastingdienst.nl','cloud.microsoft','exactonline.nl','kvk.nl','nextens.nl','office.com','sharepoint.com','simplicate.com','twinfield.com']::text[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BrowserDomains",
                table: "Tenants");
        }
    }
}
