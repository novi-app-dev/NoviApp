using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Driver and vehicle categories (special requests) from the user's list (tmp.xlsx, tabs Drivers / vehicles).
    /// Names exactly as given; a category that already exists (same type + name) is left alone.
    /// </summary>
    public partial class SeedCategories : Migration
    {
        private static readonly string[] Driver =
            ["Dostava", "Angleško", "Nemško", "Markun", "Hotel", "Žival", "Kartica", "Nekadilec", "WhatsApp", "Otroci", "BT"];

        private static readonly string[] Vehicle =
            ["Karavan", "Boljši avto", "VIP", "Višji avto", "Enoprostorec", "Kombi"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // the data moved to SeedData/metro/02-categories.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // only categories nobody uses yet (rides, companies, drivers, vehicles keep theirs)
            var names = Driver.Select(n => (1, n)).Concat(Vehicle.Select(n => (2, n)))
                .Select(r => $"(type_id = {r.Item1} AND name = '{r.Item2.Replace("'", "''")}')");
            migrationBuilder.Sql(
                "DELETE FROM categories c WHERE (" + string.Join(" OR ", names) + ")" +
                " AND NOT EXISTS (SELECT 1 FROM ride_categories x WHERE x.category_id = c.id)" +
                " AND NOT EXISTS (SELECT 1 FROM company_categories x WHERE x.category_id = c.id)" +
                " AND NOT EXISTS (SELECT 1 FROM driver_categories x WHERE x.category_id = c.id)" +
                " AND NOT EXISTS (SELECT 1 FROM vehicle_categories x WHERE x.category_id = c.id);");
        }
    }
}
