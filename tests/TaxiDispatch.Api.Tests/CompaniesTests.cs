using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class CompaniesTests(ApiFactory api)
{
    [Fact]
    public async Task Tax_number_and_post_code_are_saved_and_searchable()
    {
        var admin = api.Client(api.AdminToken);
        var taxId = $"9{Data.Next():D7}";
        object Body(string? postCode) => new
        {
            name = $"Company {Data.Next()}", companyType = "External", delayedPayment = true, discountPercent = 0,
            address = "Stegne 19", postCode, taxId = $" {taxId} ",
        };

        var created = await admin.PostJsonAsync<JsonElement>("/api/companies", Body("1000"));
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal(taxId, created.GetProperty("taxId").GetString());   // trimmed
        Assert.Equal("1000", created.GetProperty("postCode").GetString());

        await admin.PutAsJsonAsync($"/api/companies/{id}", Body("  ")).Ok();
        var saved = await admin.GetJsonAsync<JsonElement>($"/api/companies/{id}");
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("postCode").ValueKind);   // blank = none

        var found = await admin.GetJsonAsync<JsonElement>($"/api/companies?search={taxId}");
        Assert.Equal([id], found.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("id").GetInt32()).ToArray());
    }

    [Fact]
    public async Task Old_system_companies_are_not_imported_into_an_empty_database()
    {
        // ImportCompanies needs a user as created_by; the test database has none when the migrations run
        var admin = api.Client(api.AdminToken);
        var found = await admin.GetJsonAsync<JsonElement>("/api/companies?search=AVTENTA");
        Assert.Empty(found.GetProperty("items").EnumerateArray());
    }
}
