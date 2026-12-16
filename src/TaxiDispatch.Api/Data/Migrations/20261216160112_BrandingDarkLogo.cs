using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class BrandingDarkLogo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "logo_dark",
                table: "branding",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "logo_dark_type",
                table: "branding",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "chk_branding_logo_dark",
                table: "branding",
                sql: "(logo_dark IS NULL) = (logo_dark_type IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_branding_logo_dark",
                table: "branding");

            migrationBuilder.DropColumn(
                name: "logo_dark",
                table: "branding");

            migrationBuilder.DropColumn(
                name: "logo_dark_type",
                table: "branding");
        }
    }
}
