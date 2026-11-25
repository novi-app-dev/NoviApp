using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// driver_shifts (who drove which car and when; one running shift per driver and per vehicle) and unit_states
    /// (current state per car: logged-in driver, position, status). Tables only (user's choice); the driver app's car
    /// login will fill them.
    /// </summary>
    public partial class DriverShiftsAndUnitStates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "driver_shifts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    driver_id = table.Column<int>(type: "integer", nullable: false),
                    vehicle_id = table.Column<int>(type: "integer", nullable: false),
                    device_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    end_reason = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_driver_shifts", x => x.id);
                    table.CheckConstraint("chk_driver_shifts_end_reason", "end_reason IN ('logout', 'timeout', 'admin')");
                    table.CheckConstraint("chk_driver_shifts_ended", "(ended_at IS NULL) = (end_reason IS NULL) AND (ended_at IS NULL OR ended_at >= started_at)");
                    table.ForeignKey(
                        name: "fk_driver_shifts_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_driver_shifts_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "unit_states",
                columns: table => new
                {
                    vehicle_id = table.Column<int>(type: "integer", nullable: false),
                    shift_id = table.Column<long>(type: "bigint", nullable: true),
                    driver_id = table.Column<int>(type: "integer", nullable: true),
                    device_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    lat = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    lng = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    heading = table.Column<short>(type: "smallint", nullable: true),
                    status = table.Column<short>(type: "smallint", nullable: false),
                    ride_id = table.Column<long>(type: "bigint", nullable: true),
                    position_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_unit_states", x => x.vehicle_id);
                    table.CheckConstraint("chk_unit_states_point", "(lat IS NULL) = (lng IS NULL) AND (lat IS NULL OR (lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180))");
                    table.ForeignKey(
                        name: "fk_unit_states_driver_shifts_shift_id",
                        column: x => x.shift_id,
                        principalTable: "driver_shifts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_unit_states_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_unit_states_rides_ride_id",
                        column: x => x.ride_id,
                        principalTable: "rides",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_unit_states_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_driver_shifts_driver_id_started_at",
                table: "driver_shifts",
                columns: new[] { "driver_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_driver_shifts_vehicle_id_started_at",
                table: "driver_shifts",
                columns: new[] { "vehicle_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "uq_driver_shifts_running_driver",
                table: "driver_shifts",
                column: "driver_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "uq_driver_shifts_running_vehicle",
                table: "driver_shifts",
                column: "vehicle_id",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_unit_states_driver_id",
                table: "unit_states",
                column: "driver_id",
                unique: true,
                filter: "driver_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_unit_states_ride_id",
                table: "unit_states",
                column: "ride_id");

            migrationBuilder.CreateIndex(
                name: "ix_unit_states_shift_id",
                table: "unit_states",
                column: "shift_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "unit_states");

            migrationBuilder.DropTable(
                name: "driver_shifts");
        }
    }
}
