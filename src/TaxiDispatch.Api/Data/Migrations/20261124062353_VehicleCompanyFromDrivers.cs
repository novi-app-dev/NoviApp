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
            migrationBuilder.Sql("""
                UPDATE vehicles v
                SET company_id = f.company_id
                FROM (
                    SELECT default_vehicle_id AS vehicle_id, min(company_id) AS company_id
                    FROM drivers
                    WHERE default_vehicle_id IS NOT NULL AND company_id IS NOT NULL
                    GROUP BY default_vehicle_id
                    HAVING count(DISTINCT company_id) = 1
                ) f
                WHERE v.id = f.vehicle_id AND v.company_id IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // data fix: not undone (the companies set by hand afterwards can't be told apart)
        }
    }
}
