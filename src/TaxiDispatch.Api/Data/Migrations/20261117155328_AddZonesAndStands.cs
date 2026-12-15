using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddZonesAndStands : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stands",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    backup_stand_id = table.Column<int>(type: "integer", nullable: true),
                    order_value = table.Column<int>(type: "integer", nullable: false),
                    location_polygon = table.Column<string>(type: "jsonb", nullable: false),
                    address_polygon = table.Column<string>(type: "jsonb", nullable: false),
                    created_by_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by_id = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stands", x => x.id);
                    table.CheckConstraint("chk_stands_polygons", "jsonb_array_length(location_polygon) >= 3 AND jsonb_array_length(address_polygon) >= 3");
                    table.ForeignKey(
                        name: "fk_stands_stands_backup_stand_id",
                        column: x => x.backup_stand_id,
                        principalTable: "stands",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_stands_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stands_users_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "zones",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    autodispatch_distance_limit = table.Column<int>(type: "integer", nullable: true),
                    driver_pickup_maximum_minutes = table.Column<int>(type: "integer", nullable: true),
                    backup_zone_1_id = table.Column<int>(type: "integer", nullable: true),
                    backup_zone_2_id = table.Column<int>(type: "integer", nullable: true),
                    backup_zone_3_id = table.Column<int>(type: "integer", nullable: true),
                    backup_zone_4_id = table.Column<int>(type: "integer", nullable: true),
                    backup_zone_5_id = table.Column<int>(type: "integer", nullable: true),
                    order_value = table.Column<int>(type: "integer", nullable: false),
                    lat_center = table.Column<double>(type: "double precision", nullable: true),
                    lon_center = table.Column<double>(type: "double precision", nullable: true),
                    polygon = table.Column<string>(type: "jsonb", nullable: false),
                    created_by_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by_id = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_zones", x => x.id);
                    table.CheckConstraint("chk_zones_limits", "(autodispatch_distance_limit IS NULL OR autodispatch_distance_limit >= 0) AND (driver_pickup_maximum_minutes IS NULL OR driver_pickup_maximum_minutes >= 0)");
                    table.CheckConstraint("chk_zones_polygon", "jsonb_array_length(polygon) >= 3");
                    table.ForeignKey(
                        name: "fk_zones_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_zones_users_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_zones_zones_backup_zone_1_id",
                        column: x => x.backup_zone_1_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_zones_zones_backup_zone_2_id",
                        column: x => x.backup_zone_2_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_zones_zones_backup_zone_3_id",
                        column: x => x.backup_zone_3_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_zones_zones_backup_zone_4_id",
                        column: x => x.backup_zone_4_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_zones_zones_backup_zone_5_id",
                        column: x => x.backup_zone_5_id,
                        principalTable: "zones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stands_backup_stand_id",
                table: "stands",
                column: "backup_stand_id");

            migrationBuilder.CreateIndex(
                name: "ix_stands_created_by_id",
                table: "stands",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_stands_title",
                table: "stands",
                column: "title",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stands_updated_by_id",
                table: "stands",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_zones_backup_zone_1_id",
                table: "zones",
                column: "backup_zone_1_id");

            migrationBuilder.CreateIndex(
                name: "ix_zones_backup_zone_2_id",
                table: "zones",
                column: "backup_zone_2_id");

            migrationBuilder.CreateIndex(
                name: "ix_zones_backup_zone_3_id",
                table: "zones",
                column: "backup_zone_3_id");

            migrationBuilder.CreateIndex(
                name: "ix_zones_backup_zone_4_id",
                table: "zones",
                column: "backup_zone_4_id");

            migrationBuilder.CreateIndex(
                name: "ix_zones_backup_zone_5_id",
                table: "zones",
                column: "backup_zone_5_id");

            migrationBuilder.CreateIndex(
                name: "ix_zones_created_by_id",
                table: "zones",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_zones_title",
                table: "zones",
                column: "title",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_zones_updated_by_id",
                table: "zones",
                column: "updated_by_id");

            // the data moved to SeedData/metro/01-zones-stands.sql (installation data set, see Services/SeedData.cs)
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stands");

            migrationBuilder.DropTable(
                name: "zones");
        }
    }
}
