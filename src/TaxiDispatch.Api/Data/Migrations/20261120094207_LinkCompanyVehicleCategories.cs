using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Imported companies' vehicle special requests from Companys.xlsx (default_vehicle_typeN) with the user's list
    /// (vehicle_extra_typeN_title): 1 Karavan, 2 Boljši avto, 4 VIP, 5 Višji avto, 6 Enoprostorec, 7 Kombi.
    /// Only one company has one ticked: POROKA (1236), type 2. Only when the company, category and a user exist.
    /// </summary>
    public partial class LinkCompanyVehicleCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO company_categories (company_id, category_id, created_by_id)
                SELECT v.company_id, c.id, u.id
                FROM (VALUES (1236, 'Boljši avto')) AS v(company_id, category)
                JOIN categories c ON c.type_id = 2 AND c.name = v.category
                JOIN companies co ON co.id = v.company_id
                CROSS JOIN (SELECT id FROM users ORDER BY (role_id = 1 AND disabled_at IS NULL) DESC, id LIMIT 1) u
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM company_categories cc USING categories c
                WHERE c.id = cc.category_id AND c.type_id = 2 AND c.name = 'Boljši avto' AND cc.company_id = 1236;
                """);
        }
    }
}
