using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RidePaymentBreakdown : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "commission_amount",
                table: "rides",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "discount_amount",
                table: "rides",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "driver_monthly_payment",
                table: "rides",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "full_price",
                table: "rides",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "net_price",
                table: "rides",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "vat_amount",
                table: "rides",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "vat_percent",
                table: "rides",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "monthly_fee",
                table: "drivers",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "monthly_payment",
                table: "drivers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_payment",
                table: "rides",
                sql: "(full_price IS NULL AND discount_amount IS NULL AND vat_percent IS NULL AND vat_amount IS NULL AND net_price IS NULL AND commission_amount IS NULL AND driver_monthly_payment IS NULL) OR status IN ('completed', 'deleted')");

            migrationBuilder.AddCheckConstraint(
                name: "chk_rides_vat",
                table: "rides",
                sql: "vat_percent BETWEEN 0 AND 100");

            migrationBuilder.AddCheckConstraint(
                name: "chk_drivers_monthly_fee",
                table: "drivers",
                sql: "monthly_fee IS NULL OR (monthly_payment AND monthly_fee >= 0)");

            // backfill rides completed before the breakdown existed (same rules as Services/RidePayment.cs; full price
            // derived from the discount; nobody was on a monthly payment yet). Not a change to audit → triggers off.
            migrationBuilder.Sql("""
                ALTER TABLE rides DISABLE TRIGGER USER;
                WITH x AS (
                    SELECT r.id,
                           COALESCE(CASE WHEN c.taxable_entity THEN c.default_tax_rate END,
                                    (SELECT s.vat_percent FROM invoice_settings s ORDER BY s.id LIMIT 1), 9.5) AS vat,
                           CASE WHEN r.discount_percent > 0 AND r.discount_percent < 100
                                THEN GREATEST(round(r.final_price / (1 - r.discount_percent / 100) * 10) / 10, r.final_price)
                                ELSE r.final_price END AS full
                    FROM rides r LEFT JOIN companies c ON c.id = r.company_id
                    WHERE r.final_price IS NOT NULL AND r.full_price IS NULL
                )
                UPDATE rides r SET
                    full_price = x.full,
                    discount_amount = x.full - r.final_price,
                    vat_percent = x.vat,
                    net_price = round(r.final_price / (1 + x.vat / 100), 2),
                    vat_amount = r.final_price - round(r.final_price / (1 + x.vat / 100), 2),
                    commission_percent = COALESCE(r.commission_percent, 0),
                    commission_amount = round(r.final_price * COALESCE(r.commission_percent, 0) / 100, 2),
                    driver_monthly_payment = false
                FROM x WHERE x.id = r.id;
                ALTER TABLE rides ENABLE TRIGGER USER;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_payment",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_rides_vat",
                table: "rides");

            migrationBuilder.DropCheckConstraint(
                name: "chk_drivers_monthly_fee",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "commission_amount",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "discount_amount",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "driver_monthly_payment",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "full_price",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "net_price",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "vat_amount",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "vat_percent",
                table: "rides");

            migrationBuilder.DropColumn(
                name: "monthly_fee",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "monthly_payment",
                table: "drivers");
        }
    }
}
