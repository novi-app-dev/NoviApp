using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RideArrived : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "arrived_at",
                table: "rides",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_arrived",
                table: "rides",
                sql: "arrived_at IS NULL OR status NOT IN ('ordered', 'assigning')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_arrived",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "arrived_at",
                table: "rides");
        }
    }
}
