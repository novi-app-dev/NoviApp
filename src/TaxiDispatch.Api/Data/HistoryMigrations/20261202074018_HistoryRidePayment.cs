using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.HistoryMigrations
{
    /// <inheritdoc />
    public partial class HistoryRidePayment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "commission_amount",
                table: "ride_history",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "discount_amount",
                table: "ride_history",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "driver_monthly_payment",
                table: "ride_history",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "full_price",
                table: "ride_history",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "net_price",
                table: "ride_history",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "vat_amount",
                table: "ride_history",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "vat_percent",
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
                name: "commission_amount",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "discount_amount",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "driver_monthly_payment",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "full_price",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "net_price",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "vat_amount",
                table: "ride_history");

            migrationBuilder.DropColumn(
                name: "vat_percent",
                table: "ride_history");
        }
    }
}
