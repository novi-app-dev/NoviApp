using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    /// <summary>Mail server settings for the admin (one row, encrypted password) + the Data Protection key table.</summary>
    public partial class MailSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "data_protection_keys",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    friendly_name = table.Column<string>(type: "text", nullable: true),
                    xml = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_data_protection_keys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "mail_settings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    host = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    port = table.Column<int>(type: "integer", nullable: false),
                    security = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    user_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    password = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    from_address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mail_settings", x => x.id);
                    table.CheckConstraint("chk_mail_settings_port", "port BETWEEN 1 AND 65535");
                    table.CheckConstraint("chk_mail_settings_security", "security IN ('auto', 'none', 'start_tls', 'ssl_on_connect')");
                    table.CheckConstraint("chk_mail_settings_single", "id = 1");
                });

            migrationBuilder.InsertData(
                table: "mail_settings",
                columns: new[] { "id", "from_address", "host", "password", "port", "security", "user_name" },
                values: new object[] { 1, null, null, null, 587, "auto", null });

            // change history like invoice_settings; the password is ignored completely (never copied, not a change)
            migrationBuilder.Sql("""
                CREATE TABLE mail_settings_audit (
                    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    record_id bigint NOT NULL,
                    owner_id bigint,
                    operation varchar(6) NOT NULL CHECK (operation IN ('insert', 'update', 'delete')),
                    changed_at timestamptz NOT NULL DEFAULT now(),
                    changed_by_id integer REFERENCES users (id) ON DELETE SET NULL,
                    changed_fields text[] NOT NULL DEFAULT ARRAY[]::text[],
                    data jsonb NOT NULL);
                CREATE INDEX ix_mail_settings_audit_record ON mail_settings_audit (record_id, id);
                CREATE TRIGGER trg_mail_settings_audit AFTER INSERT OR UPDATE OR DELETE ON mail_settings
                    FOR EACH ROW EXECUTE FUNCTION audit_row('', '!password');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER trg_mail_settings_audit ON mail_settings; DROP TABLE mail_settings_audit;");
            migrationBuilder.DropTable(
                name: "data_protection_keys");

            migrationBuilder.DropTable(
                name: "mail_settings");
        }
    }
}
