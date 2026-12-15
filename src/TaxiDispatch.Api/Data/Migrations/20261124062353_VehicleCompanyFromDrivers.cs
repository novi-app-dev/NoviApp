using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Imported vehicles have no company. A vehicle without one gets the firm of the drivers who use it as their default
    /// vehicle, when all those drivers belong to the same firm (a car shared by drivers of different firms stays empty).
    /// One-time data fix (user's choice); the vehicles_audit trigger records it as "System".
    /// </summary>
    public partial class VehicleCompanyFromDrivers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // the data moved to SeedData/metro/10-vehicle-company.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // data fix: not undone (the companies set by hand afterwards can't be told apart)
        }
    }
}
