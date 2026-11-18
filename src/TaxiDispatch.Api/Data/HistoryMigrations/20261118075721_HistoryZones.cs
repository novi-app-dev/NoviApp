using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.HistoryMigrations
{
    /// <inheritdoc />
    public partial class HistoryZones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "stand_id",
                table: "ride_history",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stand_name",
                table: "ride_history",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "zone_id",
                table: "ride_history",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "zone_name",
                table: "ride_history",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "stand_id",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "stand_name",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "zone_id",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "zone_name",
                table: "ride_history");
        }
    }
}
