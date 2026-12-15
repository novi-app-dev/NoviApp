using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// seed_files = the installation data files already loaded (Services/SeedData.cs; no entity, raw SQL only).
    /// Databases created before the data moved out of the migrations already hold Metro's data: their files are marked
    /// as loaded so they never run twice. A new database has no zones / places yet, so nothing is marked there.
    /// </summary>
    [DbContext(typeof(TaxiDbContext))]
    [Migration("20261215150000_SeedFiles")]
    public partial class SeedFiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE seed_files (
                    name character varying(200) PRIMARY KEY,
                    applied_at timestamp with time zone NOT NULL DEFAULT now());

                INSERT INTO seed_files (name)
                SELECT 'metro/' || f FROM unnest(ARRAY['01-zones-stands.sql', '02-categories.sql', '03-companies.sql',
                    '04-drivers.sql', '05-vehicles.sql', '06-pois.sql', '07-company-categories.sql',
                    '08-company-vehicle-categories.sql', '09-company-kartica.sql', '10-vehicle-company.sql']) f
                WHERE EXISTS (SELECT 1 FROM zones) OR EXISTS (SELECT 1 FROM pois);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE seed_files;");
        }
    }
}
