using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.HistoryMigrations
{
    /// <inheritdoc />
    public partial class InitialHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EF can't declare a partitioned table: same columns as the model, PARTITION BY RANGE (ride_at).
            // Monthly partitions (ride_history_yyyy_mm) are created by RideArchiver before it inserts.
            migrationBuilder.Sql("""
                CREATE TABLE ride_history (
                    id bigint NOT NULL,
                    ride_at timestamp with time zone NOT NULL,
                    status character varying(20) NOT NULL,
                    source character varying(10) NOT NULL,
                    call_id bigint,
                    phone_number_id integer,
                    phone text,
                    client_id integer,
                    client_name text,
                    company_id integer,
                    company_name text,
                    passenger_name text,
                    passenger_phone text,
                    passengers smallint NOT NULL,
                    pickup_address text NOT NULL,
                    pickup_lat numeric(9,6),
                    pickup_lng numeric(9,6),
                    destination_address text,
                    destination_lat numeric(9,6),
                    destination_lng numeric(9,6),
                    pickup_at timestamp with time zone,
                    route_distance_km numeric(8,2),
                    route_duration_min integer,
                    tariff_id integer NOT NULL,
                    tariff_name text NOT NULL,
                    payment_type_id integer,
                    payment_type_name text,
                    discount_percent numeric(5,2),
                    signature_required boolean NOT NULL,
                    estimated_price_min numeric(10,2),
                    estimated_price_max numeric(10,2),
                    final_price numeric(10,2),
                    final_distance_km numeric(8,2),
                    wait_minutes integer,
                    driver_id integer,
                    driver_name text,
                    driver_number text,
                    vehicle_id integer,
                    vehicle_registration text,
                    assigned_at timestamp with time zone,
                    picked_up_at timestamp with time zone,
                    completed_at timestamp with time zone,
                    cancelled_at timestamp with time zone,
                    cancelled_by_id integer,
                    cancelled_by_name text,
                    cancel_reason text,
                    note text,
                    special_requests text[] NOT NULL,
                    created_by_id integer NOT NULL,
                    created_by_name text,
                    created_at timestamp with time zone NOT NULL,
                    updated_by_id integer,
                    updated_by_name text,
                    updated_at timestamp with time zone,
                    archived_at timestamp with time zone NOT NULL,
                    CONSTRAINT pk_ride_history PRIMARY KEY (id, ride_at)
                ) PARTITION BY RANGE (ride_at);
                """);
            migrationBuilder.CreateIndex(
                name: "ix_ride_history_client_id",
                table: "ride_history",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_history_company_id",
                table: "ride_history",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_history_driver_id",
                table: "ride_history",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_history_phone",
                table: "ride_history",
                column: "phone");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ride_history");
        }
    }
}
