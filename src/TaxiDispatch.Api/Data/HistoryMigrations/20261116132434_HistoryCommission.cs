using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.HistoryMigrations
{
    /// <inheritdoc />
    public partial class HistoryCommission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "assign_distance_m",
                table: "ride_history",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "commission_percent",
                table: "ride_history",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "assign_distance_m",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "commission_percent",
                table: "ride_history");
        }
    }
}
