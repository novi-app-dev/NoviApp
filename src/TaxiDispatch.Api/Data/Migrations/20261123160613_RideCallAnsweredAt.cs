using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RideCallAnsweredAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "call_answered_at",
                table: "rides",
                type: "timestamp with time zone",
                nullable: true);

            // rides whose call is still there (calls are kept a month) get its answer time now
            migrationBuilder.Sql("""
                UPDATE rides r SET call_answered_at = c.answered_at
                FROM calls c WHERE c.id = r.call_id AND c.answered_at IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "call_answered_at",
                table: "rides");
        }
    }
}
