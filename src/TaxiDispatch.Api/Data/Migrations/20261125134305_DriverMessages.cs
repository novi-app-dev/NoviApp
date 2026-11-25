using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Dispatcher ↔ driver messages (driver_messages), predefined messages for dispatchers and drivers
    /// (canned_messages.audience) and the driver app login lockout (drivers.failed_logins / locked_until). The drivers
    /// audit trigger ignores the two lockout columns completely ('!' arguments of audit_row(), see
    /// AuditCompaniesTariffsUsers), so wrong PINs don't log history lines.
    /// </summary>
    public partial class DriverMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER trg_drivers_audit ON drivers;
                CREATE TRIGGER trg_drivers_audit AFTER INSERT OR UPDATE OR DELETE ON drivers
                    FOR EACH ROW EXECUTE FUNCTION audit_row('', 'photo', 'password_hash', '!failed_logins', '!locked_until');
                """);

            migrationBuilder.AddColumn<int>(
                name: "failed_logins",
                table: "drivers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "locked_until",
                table: "drivers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "canned_messages",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    audience = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_canned_messages", x => x.id);
                    table.CheckConstraint("chk_canned_messages_audience", "audience IN ('dispatcher', 'driver')");
                });

            migrationBuilder.CreateTable(
                name: "driver_messages",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    driver_id = table.Column<int>(type: "integer", nullable: false),
                    direction = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    sent_by_id = table.Column<int>(type: "integer", nullable: true),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    read_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    read_by_id = table.Column<int>(type: "integer", nullable: true),
                    ride_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_driver_messages", x => x.id);
                    table.CheckConstraint("chk_driver_messages_direction", "direction IN ('to_driver', 'from_driver')");
                    table.CheckConstraint("chk_driver_messages_text", "length(btrim(text)) > 0");
                    table.CheckConstraint("chk_driver_messages_users", "(direction = 'to_driver' OR sent_by_id IS NULL) AND (direction = 'from_driver' OR read_by_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_driver_messages_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_driver_messages_rides_ride_id",
                        column: x => x.ride_id,
                        principalTable: "rides",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_driver_messages_users_read_by_id",
                        column: x => x.read_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_driver_messages_users_sent_by_id",
                        column: x => x.sent_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_canned_messages_audience_position",
                table: "canned_messages",
                columns: new[] { "audience", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_driver_messages_driver_id_id",
                table: "driver_messages",
                columns: new[] { "driver_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_driver_messages_read_by_id",
                table: "driver_messages",
                column: "read_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_driver_messages_ride_id",
                table: "driver_messages",
                column: "ride_id");

            migrationBuilder.CreateIndex(
                name: "ix_driver_messages_sent_by_id",
                table: "driver_messages",
                column: "sent_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_driver_messages_unread",
                table: "driver_messages",
                column: "driver_id",
                filter: "direction = 'from_driver' AND read_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER trg_drivers_audit ON drivers;
                CREATE TRIGGER trg_drivers_audit AFTER INSERT OR UPDATE OR DELETE ON drivers
                    FOR EACH ROW EXECUTE FUNCTION audit_row('', 'photo', 'password_hash');
                """);

            migrationBuilder.DropTable(
                name: "canned_messages");

            migrationBuilder.DropTable(
                name: "driver_messages");

            migrationBuilder.DropColumn(
                name: "failed_logins",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "locked_until",
                table: "drivers");
        }
    }
}
