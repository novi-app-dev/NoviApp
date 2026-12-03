using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>History of company special requests, payment types and the system settings (migration AuditPaymentTypesSettings).</summary>
[Collection(ApiCollection.Name)]
public class AuditMoreTests(ApiFactory api)
{
    private static string Kind(JsonElement e) => e.GetProperty("kind").GetString()!;
    private static string Op(JsonElement e) => e.GetProperty("operation").GetString()!;

    private static JsonElement Change(JsonElement entry, string field) =>
        entry.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == field);

    [Fact]
    public async Task Company_special_requests_added_and_removed_are_in_the_company_history()
    {
        var (supId, supToken) = await api.NewUserAsync(roleId: 2);
        var sup = api.Client(supToken);
        var admin = api.Client(api.AdminToken);
        var name = $"Audit request {Data.Next()}";
        var category = await admin.PostJsonAsync<IdDto>("/api/categories", new { typeId = 1, name });
        var company = await Data.CompanyAsync(admin);

        await sup.PutAsJsonAsync($"/api/companies/{company.Id}/categories", new[] { category.Id }).Ok();
        await sup.PutAsJsonAsync($"/api/companies/{company.Id}/categories", new[] { category.Id }).Ok(); // unchanged → no line
        await sup.PutAsJsonAsync($"/api/companies/{company.Id}/categories", Array.Empty<int>()).Ok();

        var history = await sup.GetJsonAsync<List<JsonElement>>($"/api/audit/companies/{company.Id}");
        var requests = history.Where(e => Kind(e) == "company_category").ToList();
        Assert.Equal(["delete", "insert"], requests.Select(Op).ToList()); // newest first
        Assert.All(requests, e =>
        {
            Assert.Equal(name, e.GetProperty("summary").GetProperty("category").GetString());
            Assert.Equal("Driver", e.GetProperty("summary").GetProperty("category_type").GetString());
            Assert.Equal(supId, e.GetProperty("changedById").GetInt32());
        });
        Assert.Contains(history, e => Kind(e) == "company" && Op(e) == "insert");
    }

    [Fact]
    public async Task Payment_type_changes_are_kept()
    {
        var admin = api.Client(api.AdminToken);
        var code = $"A{Data.Next()}";
        var pt = await admin.PostJsonAsync<IdDto>("/api/paymenttypes", new { code, name = "Audit pay", callCenter = true, user = true });
        await admin.PutAsJsonAsync($"/api/paymenttypes/{pt.Id}", new { code, name = "Audit pay", callCenter = false, user = true }).Ok();

        var (_, supToken) = await api.NewUserAsync(roleId: 2);
        var history = await api.Client(supToken).GetJsonAsync<List<JsonElement>>($"/api/audit/paymenttypes/{pt.Id}");
        Assert.Equal(["update", "insert"], history.Select(Op).ToList());
        Assert.Equal("payment_type", Kind(history[0]));
        Assert.True(Change(history[0], "call_center").GetProperty("old").GetBoolean());
        Assert.False(Change(history[0], "call_center").GetProperty("new").GetBoolean());

        var (_, staffToken) = await api.NewUserAsync();
        var res = await api.Client(staffToken).GetAsync($"/api/audit/paymenttypes/{pt.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Settings_history_lists_app_settings_and_invoice_settings()
    {
        var admin = api.Client(api.AdminToken);
        var before = (await admin.GetJsonAsync<JsonElement>("/api/settings/documents")).GetProperty("warnDays").GetInt32();
        var days = before == 44 ? 45 : 44;
        await admin.PutAsJsonAsync("/api/settings/documents", new { warnDays = days }).Ok();
        await admin.PutAsJsonAsync("/api/settings/documents", new { warnDays = days }).Ok(); // same value → no line

        var inv = await admin.GetJsonAsync<Dictionary<string, JsonElement>>("/api/invoices/settings");
        var footer = $"Audit footer {Data.Next()}";
        inv["footerText"] = JsonSerializer.SerializeToElement(footer);
        inv.Remove("hasLogo");
        await admin.PutAsJsonAsync("/api/invoices/settings", inv).Ok();

        var (_, supToken) = await api.NewUserAsync(roleId: 2);
        var history = await api.Client(supToken).GetJsonAsync<List<JsonElement>>("/api/audit/settings");
        var warn = history.Where(e => Kind(e) == "setting" && e.GetProperty("summary").GetProperty("key").GetString() == "DocumentWarnDays").ToList();
        Assert.Equal(days.ToString(), Change(warn[0], "DocumentWarnDays").GetProperty("new").GetString());
        Assert.Single(warn, e => Change(e, "DocumentWarnDays").GetProperty("new").GetString() == days.ToString()
                                 && e.GetProperty("changedById").ValueKind != JsonValueKind.Null);

        var invoice = history.First(e => Kind(e) == "invoice_settings");
        Assert.Equal(footer, Change(invoice, "footer_text").GetProperty("new").GetString());

        // put it back for the other tests
        await admin.PutAsJsonAsync("/api/settings/documents", new { warnDays = before }).Ok();

        var (_, staffToken) = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client(staffToken).GetAsync("/api/audit/settings")).StatusCode);
    }
}
