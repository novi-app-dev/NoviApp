using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCommission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "assign_distance_m",
                table: "rides",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "commission_percent",
                table: "rides",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "commission_percent",
                table: "drivers",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "app_settings",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    value = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    updated_by_id = table.Column<int>(type: "integer", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_settings", x => x.key);
                    table.ForeignKey(
                        name: "fk_app_settings_users_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "app_settings",
                columns: new[] { "key", "updated_at", "updated_by_id", "value" },
                values: new object[] { "CommissionPercent", null, null, "0" });

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_assign_distance",
                table: "rides",
                sql: "assign_distance_m >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_commission",
                table: "rides",
                sql: "commission_percent BETWEEN 0 AND 100");

            migrationBuilder.AddCheckConstraint(
                name: "chk_drivers_commission",
                table: "drivers",
                sql: "commission_percent BETWEEN 0 AND 100");

            migrationBuilder.CreateIndex(
                name: "ix_app_settings_updated_by_id",
                table: "app_settings",
                column: "updated_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "app_settings");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_assign_distance",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_commission",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_drivers_commission",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "assign_distance_m",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "commission_percent",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "commission_percent",
                table: "drivers");
        }
    }
}
