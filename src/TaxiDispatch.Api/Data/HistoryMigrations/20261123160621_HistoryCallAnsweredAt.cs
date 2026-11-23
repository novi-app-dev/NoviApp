using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.HistoryMigrations
{
    /// <inheritdoc />
    public partial class HistoryCallAnsweredAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "call_answered_at",
                table: "ride_history",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "call_answered_at",
                table: "ride_history");
        }
    }
}
