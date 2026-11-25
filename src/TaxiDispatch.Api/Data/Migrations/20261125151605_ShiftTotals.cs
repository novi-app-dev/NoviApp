using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Shift totals on driver_shifts (user's list: rides offered / accepted / completed, street pickups, pause, earned,
    /// cash, card, invoice), end reason takeover, ride source street.
    /// </summary>
    public partial class ShiftTotals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_source",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_driver_shifts_end_reason",
                table: "driver_shifts");

            migrationBuilder.AddColumn<decimal>(
                name: "card",
                table: "driver_shifts",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "cash",
                table: "driver_shifts",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "earned",
                table: "driver_shifts",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "invoice",
                table: "driver_shifts",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pause_seconds",
                table: "driver_shifts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "rides_accepted",
                table: "driver_shifts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "rides_completed",
                table: "driver_shifts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "rides_offered",
                table: "driver_shifts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "street_pickups",
                table: "driver_shifts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_source",
                table: "rides",
                sql: "source IN ('phone', 'app', 'web', 'street')");

            migrationBuilder.AddCheckConstraint(
                name: "chk_driver_shifts_end_reason",
                table: "driver_shifts",
                sql: "end_reason IN ('logout', 'timeout', 'admin', 'takeover')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_source",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_driver_shifts_end_reason",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "card",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "cash",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "earned",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "invoice",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "pause_seconds",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "rides_accepted",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "rides_completed",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "rides_offered",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "street_pickups",
                table: "driver_shifts");

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_source",
                table: "rides",
                sql: "source IN ('phone', 'app', 'web')");

            migrationBuilder.AddCheckConstraint(
                name: "chk_driver_shifts_end_reason",
                table: "driver_shifts",
                sql: "end_reason IN ('logout', 'timeout', 'admin')");
        }
    }
}
