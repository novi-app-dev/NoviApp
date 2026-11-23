using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// The old driver types left out of LinkCompanyCategories, with the user's mapping: default_type1, default_type3 and
    /// default_type11 in Companys.xlsx = driver category "Kartica" (177 companies; type 20 stays unlinked).
    /// Only when the company, category and a user exist; links already there are kept.
    /// </summary>
    public partial class LinkCompanyKartica : Migration
    {
        private const string Ids = """
                180, 206, 210, 356, 424, 491, 521, 544, 550, 584, 628, 629, 650, 696, 697, 705, 721, 741, 747, 756, 758, 767,
                770, 772, 783, 796, 798, 799, 801, 802, 803, 804, 807, 813, 816, 821, 824, 837, 840, 843, 844, 848, 849, 850,
                851, 859, 860, 861, 871, 886, 892, 893, 900, 903, 904, 911, 914, 916, 919, 921, 922, 923, 926, 930, 931, 934,
                936, 940, 941, 942, 943, 944, 951, 952, 956, 966, 969, 972, 985, 986, 987, 991, 997, 998, 999, 1001, 1008,
                1011, 1013, 1014, 1016, 1018, 1019, 1020, 1025, 1028, 1034, 1035, 1036, 1040, 1044, 1048, 1057, 1059, 1061,
                1062, 1064, 1066, 1067, 1075, 1076, 1081, 1082, 1087, 1088, 1089, 1092, 1100, 1102, 1104, 1105, 1107, 1110,
                1115, 1116, 1120, 1122, 1123, 1126, 1131, 1133, 1134, 1135, 1138, 1139, 1141, 1145, 1152, 1154, 1157, 1160,
                1161, 1162, 1165, 1166, 1168, 1170, 1177, 1180, 1181, 1186, 1187, 1188, 1189, 1190, 1192, 1194, 1195, 1200,
                1201, 1204, 1218, 1221, 1223, 1225, 1229, 1236, 1238, 1242, 1243, 1244, 1245, 1246, 1247, 1250, 1251, 1252
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                INSERT INTO company_categories (company_id, category_id, created_by_id)
                SELECT co.id, c.id, u.id
                FROM companies co
                JOIN categories c ON c.type_id = 1 AND c.name = 'Kartica'
                CROSS JOIN (SELECT id FROM users ORDER BY (role_id = 1 AND disabled_at IS NULL) DESC, id LIMIT 1) u
                WHERE co.id IN ({Ids})
                ON CONFLICT DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                DELETE FROM company_categories cc USING categories c
                WHERE c.id = cc.category_id AND c.type_id = 1 AND c.name = 'Kartica' AND cc.company_id IN ({Ids});
                """);
        }
    }
}
