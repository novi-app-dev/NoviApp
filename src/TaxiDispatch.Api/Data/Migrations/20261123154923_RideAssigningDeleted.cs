using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RideAssigningDeleted : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_rides_open",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_assigned",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_status",
                table: "rides");

            migrationBuilder.CreateIndex(
                name: "ix_rides_open",
                table: "rides",
                column: "status",
                filter: "status IN ('ordered', 'assigning', 'assigned', 'picked_up')");

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_assigned",
                table: "rides",
                sql: "status NOT IN ('assigning', 'assigned', 'picked_up', 'completed') OR (driver_id IS NOT NULL AND assigned_at IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_status",
                table: "rides",
                sql: "status IN ('ordered', 'assigning', 'assigned', 'picked_up', 'completed', 'cancelled', 'no_show', 'deleted')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_rides_open",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_assigned",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_status",
                table: "rides");

            migrationBuilder.CreateIndex(
                name: "ix_rides_open",
                table: "rides",
                column: "status",
                filter: "status IN ('ordered', 'assigned', 'picked_up')");

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_assigned",
                table: "rides",
                sql: "status NOT IN ('assigned', 'picked_up', 'completed') OR (driver_id IS NOT NULL AND assigned_at IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_status",
                table: "rides",
                sql: "status IN ('ordered', 'assigned', 'picked_up', 'completed', 'cancelled', 'no_show')");
        }
    }
}
