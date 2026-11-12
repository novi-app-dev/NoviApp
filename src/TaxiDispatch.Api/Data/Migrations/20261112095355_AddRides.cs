using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRides : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rides",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    call_id = table.Column<long>(type: "bigint", nullable: true),
                    phone_number_id = table.Column<int>(type: "integer", nullable: true),
                    client_id = table.Column<int>(type: "integer", nullable: true),
                    company_id = table.Column<int>(type: "integer", nullable: true),
                    passenger_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    passenger_phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    passengers = table.Column<short>(type: "smallint", nullable: false),
                    pickup_address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    pickup_lat = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    pickup_lng = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    destination_address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    destination_lat = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    destination_lng = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: true),
                    pickup_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    route_distance_km = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    route_duration_min = table.Column<int>(type: "integer", nullable: true),
                    tariff_id = table.Column<int>(type: "integer", nullable: false),
                    payment_type_id = table.Column<int>(type: "integer", nullable: true),
                    discount_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    signature_required = table.Column<bool>(type: "boolean", nullable: false),
                    estimated_price_min = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    estimated_price_max = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    final_price = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    final_distance_km = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    wait_minutes = table.Column<int>(type: "integer", nullable: true),
                    driver_id = table.Column<int>(type: "integer", nullable: true),
                    vehicle_id = table.Column<int>(type: "integer", nullable: true),
                    assigned_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    picked_up_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_id = table.Column<int>(type: "integer", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_by_id = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by_id = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rides", x => x.id);
                    table.CheckConstraint("chk_rides_assigned", "status NOT IN ('assigned', 'picked_up', 'completed') OR (driver_id IS NOT NULL AND assigned_at IS NOT NULL)");
                    table.CheckConstraint("chk_rides_cancelled", "status NOT IN ('cancelled', 'no_show') OR cancelled_at IS NOT NULL");
                    table.CheckConstraint("chk_rides_completed", "status <> 'completed' OR completed_at IS NOT NULL");
                    table.CheckConstraint("chk_rides_discount", "discount_percent BETWEEN 0 AND 100");
                    table.CheckConstraint("chk_rides_estimate", "estimated_price_min <= estimated_price_max");
                    table.CheckConstraint("chk_rides_passengers", "passengers BETWEEN 1 AND 20");
                    table.CheckConstraint("chk_rides_picked_up", "status NOT IN ('picked_up', 'completed') OR picked_up_at IS NOT NULL");
                    table.CheckConstraint("chk_rides_source", "source IN ('phone', 'app', 'web')");
                    table.CheckConstraint("chk_rides_status", "status IN ('ordered', 'assigned', 'picked_up', 'completed', 'cancelled', 'no_show')");
                    table.ForeignKey(
                        name: "fk_rides_calls_call_id",
                        column: x => x.call_id,
                        principalTable: "calls",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_rides_clients_client_id",
                        column: x => x.client_id,
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rides_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rides_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rides_payment_types_payment_type_id",
                        column: x => x.payment_type_id,
                        principalTable: "payment_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rides_phone_numbers_phone_number_id",
                        column: x => x.phone_number_id,
                        principalTable: "phone_numbers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_rides_tariffs_tariff_id",
                        column: x => x.tariff_id,
                        principalTable: "tariffs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rides_users_cancelled_by_id",
                        column: x => x.cancelled_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rides_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rides_users_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rides_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ride_categories",
                columns: table => new
                {
                    ride_id = table.Column<long>(type: "bigint", nullable: false),
                    category_id = table.Column<int>(type: "integer", nullable: false),
                    created_by_id = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ride_categories", x => new { x.ride_id, x.category_id });
                    table.ForeignKey(
                        name: "fk_ride_categories_categories_category_id",
                        column: x => x.category_id,
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ride_categories_rides_ride_id",
                        column: x => x.ride_id,
                        principalTable: "rides",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_ride_categories_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ride_categories_category_id",
                table: "ride_categories",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_categories_created_by_id",
                table: "ride_categories",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_call_id",
                table: "rides",
                column: "call_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_cancelled_by_id",
                table: "rides",
                column: "cancelled_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_client_id",
                table: "rides",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_company_id",
                table: "rides",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_completed_at",
                table: "rides",
                column: "completed_at");

            migrationBuilder.CreateIndex(
                name: "ix_rides_created_at",
                table: "rides",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_rides_created_by_id",
                table: "rides",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_driver_id",
                table: "rides",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_open",
                table: "rides",
                column: "status",
                filter: "status IN ('ordered', 'assigned', 'picked_up')");

            migrationBuilder.CreateIndex(
                name: "ix_rides_payment_type_id",
                table: "rides",
                column: "payment_type_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_phone_number_id",
                table: "rides",
                column: "phone_number_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_pickup_at",
                table: "rides",
                column: "pickup_at");

            migrationBuilder.CreateIndex(
                name: "ix_rides_tariff_id",
                table: "rides",
                column: "tariff_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_updated_by_id",
                table: "rides",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_rides_vehicle_id",
                table: "rides",
                column: "vehicle_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ride_categories");

            migrationBuilder.DropTable(
                name: "rides");
        }
    }
}
