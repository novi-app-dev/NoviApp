using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>Imported companies' special requests from Companys.xlsx with the user's driver extra list (see the .Seed.cs file).</summary>
    public partial class LinkCompanyCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // the data moved to SeedData/metro/07-company-categories.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // links of imported companies (ids up to 1252) to driver categories; the Driver "VIP" category only when unused
            migrationBuilder.Sql("""
                DELETE FROM company_categories cc USING categories c
                WHERE c.id = cc.category_id AND c.type_id = 1 AND cc.company_id <= 1252
                  AND c.name IN ('Žival', 'Nekadilec', 'WhatsApp', 'Otroci', 'BT', 'VIP', 'Dostava', 'Angleško', 'Nemško', 'Markun', 'Hotel');
                DELETE FROM categories c WHERE c.type_id = 1 AND c.name = 'VIP'
                  AND NOT EXISTS (SELECT 1 FROM ride_categories x WHERE x.category_id = c.id)
                  AND NOT EXISTS (SELECT 1 FROM company_categories x WHERE x.category_id = c.id)
                  AND NOT EXISTS (SELECT 1 FROM driver_categories x WHERE x.category_id = c.id);
                """);
        }
    }
}
