using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Numbered invoice PDFs for completed rides (staff + external partners), invoice settings.</summary>
[Collection(ApiCollection.Name)]
public class InvoiceTests(ApiFactory api)
{
    private static readonly object Settings = new
    {
        issuerName = "Taxi Test d.o.o.", address = "Dunajska cesta 1", postCity = "1000 Ljubljana", taxId = "12345678",
        vatId = "SI12345678", iban = "si56 0201 0001 2345 678", bank = "NLB", phone = "01 123 45 67",
        footerText = "Vpisano pri Okrožnem sodišču v Ljubljani.", vatPercent = 9.5m, numberPrefix = "T-", dueDays = 15,
    };

    private async Task<(HttpClient Staff, int DriverId, int VehicleId)> SetupAsync()
    {
        var admin = api.Client(api.AdminToken);
        await admin.PutAsJsonAsync("/api/invoices/settings", Settings).Ok();
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        return (api.Client((await api.NewUserAsync()).Token), driver.Id, vehicle.Id);
    }

    [Fact]
    public async Task Completed_ride_gets_one_numbered_invoice_with_vat_and_a_pdf()
    {
        var (staff, driverId, vehicleId) = await SetupAsync();
        var ride = await Data.RideAsync(staff, destination: "Letališče Jožeta Pučnika");
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsync($"/api/invoices/ride/{ride.Id}", null)).StatusCode); // not completed
        await Data.CompleteAsync(staff, ride.Id, driverId, vehicleId, 32.85m);

        var invoice = await staff.PostJsonAsync<JsonElement>($"/api/invoices/ride/{ride.Id}", null);
        var number = invoice.GetProperty("number").GetString()!;
        Assert.Matches(@"^T-\d{4}-\d{5}$", number);
        Assert.Equal(32.85m, invoice.GetProperty("gross").GetDecimal());
        Assert.Equal(30.00m, invoice.GetProperty("net").GetDecimal()); // 32.85 / 1.095
        Assert.Equal(2.85m, invoice.GetProperty("vat").GetDecimal());
        Assert.Equal(9.5m, invoice.GetProperty("vatPercent").GetDecimal());

        // asking again gives the same invoice, the next ride the next number
        var again = await staff.PostJsonAsync<JsonElement>($"/api/invoices/ride/{ride.Id}", null);
        Assert.Equal(number, again.GetProperty("number").GetString());
        var second = await Data.RideAsync(staff);
        await Data.CompleteAsync(staff, second.Id, driverId, vehicleId, 10m);
        var next = (await staff.PostJsonAsync<JsonElement>($"/api/invoices/ride/{second.Id}", null)).GetProperty("number").GetString()!;
        Assert.Equal(int.Parse(number[^5..]) + 1, int.Parse(next[^5..]));

        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/invoices/{invoice.GetProperty("id").GetInt32()}/pdf");
        req.Headers.AcceptLanguage.ParseAdd("sl");
        var pdf = await staff.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 5000);
    }

    [Fact]
    public async Task Taxable_company_rate_and_due_date_and_partner_access()
    {
        var (staff, driverId, vehicleId) = await SetupAsync();
        var admin = api.Client(api.AdminToken);
        var hotel = await admin.PostJsonAsync<IdDto>("/api/companies", new
        {
            name = $"Hotel {Data.Next()}", companyType = "External", delayedPayment = true, discountPercent = 0,
            taxableEntity = true, defaultTaxRate = 22m, taxId = "87654321", address = "Miklošičeva 1",
        });
        var ride = await Data.RideAsync(staff, hotel.Id);
        await Data.CompleteAsync(staff, ride.Id, driverId, vehicleId, 122m);

        // the hotel's user issues + downloads it; another company's user can't
        var name = "p" + Guid.NewGuid().ToString("N")[..10];
        await admin.PostAsJsonAsync("/api/users", new { username = name, fullName = name, password = "test-password", roleId = 5, companyId = hotel.Id }).Ok();
        var partner = api.Client(await api.LoginAsync(name, "test-password"));
        var invoice = await partner.PostJsonAsync<JsonElement>($"/api/partner/rides/{ride.Id}/invoice", null);
        Assert.Equal(22m, invoice.GetProperty("vatPercent").GetDecimal());
        Assert.Equal(100m, invoice.GetProperty("net").GetDecimal());
        var id = invoice.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await partner.GetAsync($"/api/partner/invoices/{id}/pdf")).StatusCode);

        var other = await admin.PostJsonAsync<IdDto>("/api/companies", new { name = $"Other {Data.Next()}", companyType = "External", delayedPayment = false, discountPercent = 0 });
        var otherName = "p" + Guid.NewGuid().ToString("N")[..10];
        await admin.PostAsJsonAsync("/api/users", new { username = otherName, fullName = otherName, password = "test-password", roleId = 5, companyId = other.Id }).Ok();
        var stranger = api.Client(await api.LoginAsync(otherName, "test-password"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/partner/invoices/{id}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/partner/rides/{ride.Id}/invoice", null)).StatusCode);
        // staff see the same invoice
        Assert.Equal(id, (await staff.GetJsonAsync<JsonElement>($"/api/invoices/ride/{ride.Id}")).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Settings_and_logo_are_admin_only()
    {
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PutAsJsonAsync("/api/invoices/settings", Settings)).StatusCode);
        await admin.PutAsJsonAsync("/api/invoices/settings", Settings).Ok();
        var s = await admin.GetJsonAsync<JsonElement>("/api/invoices/settings");
        Assert.Equal("SI56020100012345678", s.GetProperty("iban").GetString());

        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        using var bad = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "logo.gif" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync("/api/invoices/settings/logo", bad)).StatusCode);
        using var good = new MultipartFormDataContent { { new ByteArrayContent(png), "file", "logo.png" } };
        await admin.PutAsync("/api/invoices/settings/logo", good).Ok();
        Assert.True((await admin.GetJsonAsync<JsonElement>("/api/invoices/settings")).GetProperty("hasLogo").GetBoolean());
        await admin.DeleteAsync("/api/invoices/settings/logo").Ok();
        Assert.False((await admin.GetJsonAsync<JsonElement>("/api/invoices/settings")).GetProperty("hasLogo").GetBoolean());
    }
}
