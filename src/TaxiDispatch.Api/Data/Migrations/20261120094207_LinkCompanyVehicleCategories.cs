using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Imported companies' vehicle special requests from Companys.xlsx (default_vehicle_typeN) with the user's list
    /// (vehicle_extra_typeN_title): 1 Karavan, 2 Boljši avto, 4 VIP, 5 Višji avto, 6 Enoprostorec, 7 Kombi.
    /// Only one company has one ticked: POROKA (1236), type 2. Only when the company, category and a user exist.
    /// </summary>
    public partial class LinkCompanyVehicleCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // the data moved to SeedData/metro/08-company-vehicle-categories.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM company_categories cc USING categories c
                WHERE c.id = cc.category_id AND c.type_id = 2 AND c.name = 'Boljši avto' AND cc.company_id = 1236;
                """);
        }
    }
}
