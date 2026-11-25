using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>unit_states: position (true / false), taximeter, last_task (user's columns).</summary>
    public partial class UnitStateTaximeter : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "last_task",
                table: "unit_states",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "position",
                table: "unit_states",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<short>(
                name: "taximeter",
                table: "unit_states",
                type: "smallint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "last_task",
                table: "unit_states");

            migrationBuilder.DropColumn(
                name: "position",
                table: "unit_states");

            migrationBuilder.DropColumn(
                name: "taximeter",
                table: "unit_states");
        }
    }
}
