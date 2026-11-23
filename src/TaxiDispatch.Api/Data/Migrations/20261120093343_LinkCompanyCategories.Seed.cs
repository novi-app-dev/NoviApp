// Generated from Companys.xlsx default_type1..20 with the user's list (driver_extra_typeN_title):
// 2 = Žival, 4 = Nekadilec, 5 = WhatsApp, 6 = Otroci, 7 = BT, 8 = VIP, 10 = Dostava, 12 = Angleško, 13 = Nemško, 14 = Markun, 15 = Hotel. Types 1, 3, 11, 20 not in the list -> not linked.
// 129 links: VIP 9, Hotel 5, Angleško 53, WhatsApp 9, Nekadilec 48, BT 4, Markun 1.
namespace TaxiDispatch.Api.Data.Migrations
{
    public partial class LinkCompanyCategories
    {
        /// <summary>
        /// Driver category "VIP" (the old system had VIP as a driver extra; until now only a Vehicle "VIP" existed), then the
        /// imported companies' special requests. Only for companies and categories that exist, only when a user exists
        /// (created_by is required); links already there are kept.
        /// </summary>
        private const string SeedSql = """
                SELECT 1; -- the installation data is not part of this repository
            """;
    }
}
