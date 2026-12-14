using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ChatBots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_source",
                table: "rides");

            migrationBuilder.AddColumn<long>(
                name: "chat_session_id",
                table: "ride_ratings",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "chat_bots",
                columns: table => new
                {
                    channel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    token = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    webhook_secret = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    phone_number_id = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    app_secret = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    bot_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chat_bots", x => x.channel);
                    table.CheckConstraint("chk_chat_bots_channel", "channel IN ('telegram', 'whatsapp', 'viber', 'signal')");
                    table.ForeignKey(
                        name: "fk_chat_bots_users_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "chat_sessions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    channel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    chat_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    phone_number_id = table.Column<int>(type: "integer", nullable: true),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    draft = table.Column<string>(type: "jsonb", nullable: true),
                    ride_id = table.Column<long>(type: "bigint", nullable: true),
                    last_status_sent = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    arrived_sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chat_sessions", x => x.id);
                    table.CheckConstraint("chk_chat_sessions_channel", "channel IN ('telegram', 'whatsapp', 'viber', 'signal')");
                    table.CheckConstraint("chk_chat_sessions_language", "language IN ('en', 'sl', 'de', 'sr')");
                    table.CheckConstraint("chk_chat_sessions_state", "state IN ('need_phone', 'need_pickup', 'pick_pickup', 'need_destination', 'pick_destination', 'confirm', 'ride', 'rate_comment')");
                    table.ForeignKey(
                        name: "fk_chat_sessions_phone_numbers_phone_number_id",
                        column: x => x.phone_number_id,
                        principalTable: "phone_numbers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_chat_sessions_rides_ride_id",
                        column: x => x.ride_id,
                        principalTable: "rides",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.InsertData(
                table: "chat_bots",
                columns: new[] { "channel", "app_secret", "bot_name", "enabled", "last_error", "phone_number_id", "token", "updated_at", "updated_by_id", "webhook_secret" },
                values: new object[,]
                {
                    { "telegram", null, null, false, null, null, null, null, null, null },
                    { "viber", null, null, false, null, null, null, null, null, null },
                    { "whatsapp", null, null, false, null, null, null, null, null, null }
                });

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_source",
                table: "rides",
                sql: "source IN ('phone', 'app', 'web', 'street', 'telegram', 'whatsapp', 'viber', 'signal')");

            migrationBuilder.CreateIndex(
                name: "ix_ride_ratings_chat_session_id",
                table: "ride_ratings",
                column: "chat_session_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_ratings_ride_id_chat_session_id",
                table: "ride_ratings",
                columns: new[] { "ride_id", "chat_session_id" },
                unique: true,
                filter: "chat_session_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_chat_bots_updated_by_id",
                table: "chat_bots",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_chat_sessions_channel_chat_id",
                table: "chat_sessions",
                columns: new[] { "channel", "chat_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_chat_sessions_phone_number_id",
                table: "chat_sessions",
                column: "phone_number_id");

            migrationBuilder.CreateIndex(
                name: "ix_chat_sessions_ride_id",
                table: "chat_sessions",
                column: "ride_id");

            migrationBuilder.AddForeignKey(
                name: "fk_ride_ratings_chat_sessions_chat_session_id",
                table: "ride_ratings",
                column: "chat_session_id",
                principalTable: "chat_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_ride_ratings_chat_sessions_chat_session_id",
                table: "ride_ratings");

            migrationBuilder.DropTable(
                name: "chat_bots");

            migrationBuilder.DropTable(
                name: "chat_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_source",
                table: "rides");

            migrationBuilder.DropIndex(
                name: "ix_ride_ratings_chat_session_id",
                table: "ride_ratings");

            migrationBuilder.DropIndex(
                name: "ix_ride_ratings_ride_id_chat_session_id",
                table: "ride_ratings");

            migrationBuilder.DropColumn(
                name: "chat_session_id",
                table: "ride_ratings");

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_source",
                table: "rides",
                sql: "source IN ('phone', 'app', 'web', 'street')");
        }
    }
}
