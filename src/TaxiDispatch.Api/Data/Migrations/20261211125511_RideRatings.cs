using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RideRatings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ride_ratings",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ride_id = table.Column<long>(type: "bigint", nullable: false),
                    ride_email_id = table.Column<long>(type: "bigint", nullable: true),
                    driver_id = table.Column<int>(type: "integer", nullable: true),
                    stars = table.Column<short>(type: "smallint", nullable: false),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ride_ratings", x => x.id);
                    table.CheckConstraint("chk_ride_ratings_stars", "stars BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "fk_ride_ratings_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_ride_ratings_ride_emails_ride_email_id",
                        column: x => x.ride_email_id,
                        principalTable: "ride_emails",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ride_ratings_created_at",
                table: "ride_ratings",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_ride_ratings_driver_id_created_at",
                table: "ride_ratings",
                columns: new[] { "driver_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ride_ratings_ride_email_id",
                table: "ride_ratings",
                column: "ride_email_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ride_ratings_ride_id",
                table: "ride_ratings",
                column: "ride_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ride_ratings");
        }
    }
}
