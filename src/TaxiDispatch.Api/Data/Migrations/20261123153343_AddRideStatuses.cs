using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRideStatuses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ride_statuses",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    color = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ride_statuses", x => x.id);
                    table.CheckConstraint("chk_ride_statuses_color", "color ~ '^[0-9A-F]{6}$'");
                });

            migrationBuilder.InsertData(
                table: "ride_statuses",
                columns: new[] { "id", "color", "name" },
                values: new object[,]
                {
                    { (short)0, "FFFFFF", "New customer" },
                    { (short)1, "D3D3D3", "Assigning unit" },
                    { (short)2, "D8BFD8", "Drive to target" },
                    { (short)3, "B0E0E6", "Driving target" },
                    { (short)4, "90EE90", "Target done" },
                    { (short)5, "FFA07A", "Nocustomer" },
                    { (short)6, "FFD700", "Cancelled" },
                    { (short)7, "FF4500", "Unprocessed" },
                    { (short)8, "000000", "Deleted" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ride_statuses");
        }
    }
}
