using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RideEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "mail_language",
                table: "rides",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ride_emails",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ride_id = table.Column<long>(type: "bigint", nullable: false),
                    company_id = table.Column<int>(type: "integer", nullable: true),
                    to_address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    invoice_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ride_emails", x => x.id);
                    table.CheckConstraint("chk_ride_emails_language", "language IN ('en', 'sl', 'de', 'sr')");
                    table.CheckConstraint("chk_ride_emails_sent", "(status = 'sent') = (sent_at IS NOT NULL)");
                    table.CheckConstraint("chk_ride_emails_status", "status IN ('pending', 'sent', 'failed')");
                    table.ForeignKey(
                        name: "fk_ride_emails_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_ride_emails_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_ride_emails_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_mail_language",
                table: "rides",
                sql: "mail_language IN ('en', 'sl', 'de', 'sr')");

            migrationBuilder.CreateIndex(
                name: "ix_ride_emails_company_id",
                table: "ride_emails",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_emails_created_by_id",
                table: "ride_emails",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_emails_invoice_id",
                table: "ride_emails",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_ride_emails_pending",
                table: "ride_emails",
                column: "next_attempt_at",
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_ride_emails_ride_id",
                table: "ride_emails",
                column: "ride_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ride_emails");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_mail_language",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "mail_language",
                table: "rides");
        }
    }
}
