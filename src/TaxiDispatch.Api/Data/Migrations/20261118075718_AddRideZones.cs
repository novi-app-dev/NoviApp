using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRideZones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "stand_id",
                table: "rides",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "zone_id",
                table: "rides",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_rides_stand_id",
                table: "rides",
                column: "stand_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_zone_id",
                table: "rides",
                column: "zone_id");

            migrationBuilder.AddForeignKey(
                name: "fk_rides_stands_stand_id",
                table: "rides",
                column: "stand_id",
                principalTable: "stands",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_rides_zones_zone_id",
                table: "rides",
                column: "zone_id",
                principalTable: "zones",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_rides_stands_stand_id",
                table: "rides");

            migrationBuilder.DropForeignKey(
                name: "fk_rides_zones_zone_id",
                table: "rides");

            migrationBuilder.DropIndex(
                name: "ix_rides_stand_id",
                table: "rides");

            migrationBuilder.DropIndex(
                name: "ix_rides_zone_id",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "stand_id",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "zone_id",
                table: "rides");
        }
    }
}
