using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>pois table + the old system's 48 526 custom locations from poi.xlsx (see the .Seed.cs file).</summary>
    public partial class ImportPois : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pois",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    lat = table.Column<double>(type: "double precision", nullable: false),
                    lng = table.Column<double>(type: "double precision", nullable: false),
                    created_by_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by_id = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pois", x => x.id);
                    table.CheckConstraint("chk_pois_point", "lat BETWEEN -90 AND 90 AND lng BETWEEN -180 AND 180");
                    table.ForeignKey(
                        name: "fk_pois_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_pois_users_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pois_created_by_id",
                table: "pois",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_pois_title",
                table: "pois",
                column: "title");

            migrationBuilder.CreateIndex(
                name: "ix_pois_updated_by_id",
                table: "pois",
                column: "updated_by_id");

            // the data moved to SeedData/metro/06-pois.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pois");
        }
    }
}
