using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class UnitPositionsTitleIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_unit_positions_unit_title_recorded_at",
                table: "unit_positions",
                columns: new[] { "unit_title", "recorded_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_unit_positions_unit_title_recorded_at",
                table: "unit_positions");
        }
    }
}
