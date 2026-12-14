using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MailSendGrid : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "api_key",
                table: "mail_settings",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "provider",
                table: "mail_settings",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "smtp");

            migrationBuilder.UpdateData(
                table: "mail_settings",
                keyColumn: "id",
                keyValue: 1,
                columns: new[] { "api_key", "provider" },
                values: new object[] { null, "smtp" });

            migrationBuilder.AddCheckConstraint(
                name: "chk_mail_settings_provider",
                table: "mail_settings",
                sql: "provider IN ('smtp', 'sendgrid')");

            // the SendGrid API key is never copied to mail_settings_audit (like the password)
            migrationBuilder.Sql("""
                DROP TRIGGER trg_mail_settings_audit ON mail_settings;
                CREATE TRIGGER trg_mail_settings_audit AFTER INSERT OR UPDATE OR DELETE ON mail_settings
                    FOR EACH ROW EXECUTE FUNCTION audit_row('', '!password', '!api_key');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER trg_mail_settings_audit ON mail_settings;
                CREATE TRIGGER trg_mail_settings_audit AFTER INSERT OR UPDATE OR DELETE ON mail_settings
                    FOR EACH ROW EXECUTE FUNCTION audit_row('', '!password');
                """);

            migrationBuilder.DropCheckConstraint(
                name: "chk_mail_settings_provider",
                table: "mail_settings");

            migrationBuilder.DropColumn(
                name: "api_key",
                table: "mail_settings");

            migrationBuilder.DropColumn(
                name: "provider",
                table: "mail_settings");
        }
    }
}
