using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>tax_id + post_code on companies, then the old system's companies from Companys.xlsx (see the .Seed.cs file).</summary>
    public partial class ImportCompanies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "post_code",
                table: "companies",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tax_id",
                table: "companies",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_companies_tax_id",
                table: "companies",
                column: "tax_id");

            // the data moved to SeedData/metro/03-companies.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // imported companies nothing uses yet (rides, phone numbers, clients, ... keep theirs)
            migrationBuilder.Sql($"""
                DELETE FROM companies c WHERE c.id IN ({ImportedIds})
                AND NOT EXISTS (SELECT 1 FROM clients x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM company_categories x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM phone_numbers x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM drivers x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM vehicles x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM rides x WHERE x.company_id = c.id);
                """);

            migrationBuilder.DropIndex(
                name: "ix_companies_tax_id",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "post_code",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "tax_id",
                table: "companies");
        }
    }
}
