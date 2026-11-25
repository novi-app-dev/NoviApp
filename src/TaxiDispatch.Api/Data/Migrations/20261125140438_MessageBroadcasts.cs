using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Messages to many drivers (user's request: all drivers or only the working ones): message_broadcasts + one
    /// driver_messages copy per driver (broadcast_id).
    /// </summary>
    public partial class MessageBroadcasts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "broadcast_id",
                table: "driver_messages",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "message_broadcasts",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    audience = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    sent_by_id = table.Column<int>(type: "integer", nullable: false),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    recipients = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_message_broadcasts", x => x.id);
                    table.CheckConstraint("chk_message_broadcasts_audience", "audience IN ('all', 'working')");
                    table.ForeignKey(
                        name: "fk_message_broadcasts_users_sent_by_id",
                        column: x => x.sent_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_driver_messages_broadcast_id",
                table: "driver_messages",
                column: "broadcast_id");

            migrationBuilder.AddCheckConstraint(
                name: "chk_driver_messages_broadcast",
                table: "driver_messages",
                sql: "broadcast_id IS NULL OR direction = 'to_driver'");

            migrationBuilder.CreateIndex(
                name: "ix_message_broadcasts_sent_by_id",
                table: "message_broadcasts",
                column: "sent_by_id");

            migrationBuilder.AddForeignKey(
                name: "fk_driver_messages_message_broadcasts_broadcast_id",
                table: "driver_messages",
                column: "broadcast_id",
                principalTable: "message_broadcasts",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_driver_messages_message_broadcasts_broadcast_id",
                table: "driver_messages");

            migrationBuilder.DropTable(
                name: "message_broadcasts");

            migrationBuilder.DropIndex(
                name: "ix_driver_messages_broadcast_id",
                table: "driver_messages");

            migrationBuilder.DropCheckConstraint(
                name: "chk_driver_messages_broadcast",
                table: "driver_messages");

            migrationBuilder.DropColumn(
                name: "broadcast_id",
                table: "driver_messages");
        }
    }
}
