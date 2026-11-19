using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPrebookAlert : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "prebook_alert_minutes",
                table: "rides",
                type: "integer",
                nullable: true);

            migrationBuilder.InsertData(
                table: "app_settings",
                columns: new[] { "key", "updated_at", "updated_by_id", "value" },
                values: new object[,]
                {
                    { "PrebookAlertDefault", null, null, "15" },
                    { "PrebookAlertOptions", null, null, "15,30,45,60" }
                });

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_prebook_alert",
                table: "rides",
                sql: "prebook_alert_minutes IS NULL OR prebook_alert_minutes BETWEEN 0 AND 1440");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_prebook_alert",
                table: "rides");

            migrationBuilder.DeleteData(
                table: "app_settings",
                keyColumn: "key",
                keyValue: "PrebookAlertDefault");

            migrationBuilder.DeleteData(
                table: "app_settings",
                keyColumn: "key",
                keyValue: "PrebookAlertOptions");

            migrationBuilder.DropColumn(
                name: "prebook_alert_minutes",
                table: "rides");
        }
    }
}
