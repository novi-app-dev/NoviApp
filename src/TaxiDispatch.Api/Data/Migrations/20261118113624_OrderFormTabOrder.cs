using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class OrderFormTabOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "app_settings",
                columns: new[] { "key", "updated_at", "updated_by_id", "value" },
                values: new object[] { "OrderFormTabOrder", null, null, "pickup,destination,note,company,submit" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "app_settings",
                keyColumn: "key",
                keyValue: "OrderFormTabOrder");
        }
    }
}
