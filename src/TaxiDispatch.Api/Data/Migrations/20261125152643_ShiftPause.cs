using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>driver_shifts.pause_started_at (user's choice) for the driver app's Pause / Resume.</summary>
    public partial class ShiftPause : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "pause_started_at",
                table: "driver_shifts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "chk_driver_shifts_pause",
                table: "driver_shifts",
                sql: "ended_at IS NULL OR pause_started_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_driver_shifts_pause",
                table: "driver_shifts");

            migrationBuilder.DropColumn(
                name: "pause_started_at",
                table: "driver_shifts");
        }
    }
}
