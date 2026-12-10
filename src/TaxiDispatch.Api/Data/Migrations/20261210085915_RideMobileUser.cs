using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RideMobileUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "mobile_user_id",
                table: "rides",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "mobile_user_id",
                table: "ride_emails",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_rides_mobile_user_id",
                table: "rides",
                column: "mobile_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_emails_mobile_user_id",
                table: "ride_emails",
                column: "mobile_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_ride_emails_mobile_users_mobile_user_id",
                table: "ride_emails",
                column: "mobile_user_id",
                principalTable: "mobile_users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_rides_mobile_users_mobile_user_id",
                table: "rides",
                column: "mobile_user_id",
                principalTable: "mobile_users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_ride_emails_mobile_users_mobile_user_id",
                table: "ride_emails");

            migrationBuilder.DropForeignKey(
                name: "fk_rides_mobile_users_mobile_user_id",
                table: "rides");

            migrationBuilder.DropIndex(
                name: "ix_rides_mobile_user_id",
                table: "rides");

            migrationBuilder.DropIndex(
                name: "ix_ride_emails_mobile_user_id",
                table: "ride_emails");

            migrationBuilder.DropColumn(
                name: "mobile_user_id",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "mobile_user_id",
                table: "ride_emails");
        }
    }
}
