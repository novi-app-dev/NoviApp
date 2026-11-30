using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RideOffers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ride_offers",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ride_id = table.Column<long>(type: "bigint", nullable: false),
                    driver_id = table.Column<int>(type: "integer", nullable: false),
                    vehicle_id = table.Column<int>(type: "integer", nullable: true),
                    offered_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    answered_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    answer = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ride_offers", x => x.id);
                    table.CheckConstraint("chk_ride_offers_answer", "answer IN ('accepted', 'declined', 'timeout', 'withdrawn')");
                    table.CheckConstraint("chk_ride_offers_answered", "(answer IS NULL) = (answered_at IS NULL) AND (answered_at IS NULL OR answered_at >= offered_at)");
                    table.ForeignKey(
                        name: "fk_ride_offers_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ride_offers_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ride_offers_driver_id_offered_at",
                table: "ride_offers",
                columns: new[] { "driver_id", "offered_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ride_offers_ride_id",
                table: "ride_offers",
                column: "ride_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_offers_vehicle_id",
                table: "ride_offers",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "uq_ride_offers_waiting",
                table: "ride_offers",
                column: "ride_id",
                unique: true,
                filter: "answer IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ride_offers");
        }
    }
}
