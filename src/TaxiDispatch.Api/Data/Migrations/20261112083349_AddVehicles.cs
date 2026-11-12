using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "default_vehicle_id",
                table: "drivers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "vehicles",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    registration = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    vehicle_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    make = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    model = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    color = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    year = table.Column<short>(type: "smallint", nullable: true),
                    seats = table.Column<short>(type: "smallint", nullable: false),
                    vin = table.Column<string>(type: "character varying(17)", maxLength: 17, nullable: true),
                    company_id = table.Column<int>(type: "integer", nullable: true),
                    blocked = table.Column<bool>(type: "boolean", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    deactivated_by_id = table.Column<int>(type: "integer", nullable: true),
                    deactivated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by_id = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by_id = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicles", x => x.id);
                    table.CheckConstraint("chk_vehicles_deactivated", "(deactivated_by_id IS NULL) = (deactivated_at IS NULL) AND active = (deactivated_at IS NULL)");
                    table.CheckConstraint("chk_vehicles_seats", "seats BETWEEN 1 AND 20");
                    table.CheckConstraint("chk_vehicles_year", "year IS NULL OR year BETWEEN 1950 AND 2100");
                    table.ForeignKey(
                        name: "fk_vehicles_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vehicles_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vehicles_users_deactivated_by_id",
                        column: x => x.deactivated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vehicles_users_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vehicle_categories",
                columns: table => new
                {
                    vehicle_id = table.Column<int>(type: "integer", nullable: false),
                    category_id = table.Column<int>(type: "integer", nullable: false),
                    created_by_id = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_categories", x => new { x.vehicle_id, x.category_id });
                    table.ForeignKey(
                        name: "fk_vehicle_categories_categories_category_id",
                        column: x => x.category_id,
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vehicle_categories_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vehicle_categories_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "vehicle_documents",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    vehicle_id = table.Column<int>(type: "integer", nullable: false),
                    document_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    document_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    issued_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    issued_on = table.Column<DateOnly>(type: "date", nullable: true),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: false),
                    created_by_id = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_by_id = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_documents", x => x.id);
                    table.CheckConstraint("chk_vehicle_documents_dates", "issued_on IS NULL OR issued_on <= valid_until");
                    table.CheckConstraint("chk_vehicle_documents_type", "document_type IN ('registration', 'insurance', 'technical_inspection', 'taxi_licence')");
                    table.ForeignKey(
                        name: "fk_vehicle_documents_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vehicle_documents_users_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vehicle_documents_vehicles_vehicle_id",
                        column: x => x.vehicle_id,
                        principalTable: "vehicles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_drivers_default_vehicle_id",
                table: "drivers",
                column: "default_vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_categories_category_id",
                table: "vehicle_categories",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_categories_created_by_id",
                table: "vehicle_categories",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_documents_created_by_id",
                table: "vehicle_documents",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_documents_document_type_document_number",
                table: "vehicle_documents",
                columns: new[] { "document_type", "document_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_documents_updated_by_id",
                table: "vehicle_documents",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_documents_valid_until",
                table: "vehicle_documents",
                column: "valid_until");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_documents_vehicle_id",
                table: "vehicle_documents",
                column: "vehicle_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_company_id",
                table: "vehicles",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_created_by_id",
                table: "vehicles",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_deactivated_by_id",
                table: "vehicles",
                column: "deactivated_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_registration",
                table: "vehicles",
                column: "registration",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_updated_by_id",
                table: "vehicles",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_vehicle_number",
                table: "vehicles",
                column: "vehicle_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_vin",
                table: "vehicles",
                column: "vin",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_drivers_vehicles_default_vehicle_id",
                table: "drivers",
                column: "default_vehicle_id",
                principalTable: "vehicles",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_drivers_vehicles_default_vehicle_id",
                table: "drivers");

            migrationBuilder.DropTable(
                name: "vehicle_categories");

            migrationBuilder.DropTable(
                name: "vehicle_documents");

            migrationBuilder.DropTable(
                name: "vehicles");

            migrationBuilder.DropIndex(
                name: "ix_drivers_default_vehicle_id",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "default_vehicle_id",
                table: "drivers");
        }
    }
}
