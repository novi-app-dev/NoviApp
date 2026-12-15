using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>Photo on drivers, then the old system's drivers + their firms + taxi permits from Drivers.xlsx (see the .Seed.cs file).</summary>
    public partial class ImportDrivers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "photo",
                table: "drivers",
                type: "bytea",
                nullable: true);

            // the data moved to SeedData/metro/04-drivers.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // imported drivers without rides (their documents / categories / payment info go with them), then the driver firms nothing uses
            migrationBuilder.Sql($"""
                DELETE FROM drivers d WHERE d.id IN ({ImportedIds})
                AND NOT EXISTS (SELECT 1 FROM rides x WHERE x.driver_id = d.id);
                DELETE FROM companies c WHERE c.notes = 'Driver firm (imported from the old system)'
                AND NOT EXISTS (SELECT 1 FROM clients x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM company_categories x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM phone_numbers x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM drivers x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM vehicles x WHERE x.company_id = c.id)
                AND NOT EXISTS (SELECT 1 FROM rides x WHERE x.company_id = c.id);
                """);

            migrationBuilder.DropColumn(
                name: "photo",
                table: "drivers");
        }
    }
}
