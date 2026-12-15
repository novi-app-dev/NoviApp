using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>The old system's vehicles from vehicles.xlsx + drivers linked to their car (see the .Seed.cs file).</summary>
    public partial class ImportVehicles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // the data moved to SeedData/metro/05-vehicles.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // imported vehicles no ride uses (documents / categories go with them; drivers' default vehicle is set to NULL)
            migrationBuilder.Sql($"""
                DELETE FROM vehicles v WHERE v.id IN ({ImportedIds})
                AND NOT EXISTS (SELECT 1 FROM rides x WHERE x.vehicle_id = v.id);
                """);
        }
    }
}
