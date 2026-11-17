using System.Net;
using System.Text.Json;
using ClosedXML.Excel;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class StatementTests(ApiFactory api)
{
    [Fact]
    public async Task Statement_adds_live_and_archived_rides_and_exports_to_excel()
    {
        var admin = api.Client(api.AdminToken);
        var company = await Data.CompanyAsync(admin, name: $"Statement Hotel {Data.Next()}");
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);

        var archivedRide = await Data.RideAsync(admin, companyId: company.Id);
        await Data.CompleteAsync(admin, archivedRide.Id, driver.Id, vehicle.Id, 12.50m);
        var archived = await admin.PostJsonAsync<JsonElement>("/api/rides/archive-now?afterDays=0", null);
        Assert.True(archived.GetProperty("archived").GetInt32() >= 1);

        var liveRide = await Data.RideAsync(admin, companyId: company.Id);
        await Data.CompleteAsync(admin, liveRide.Id, driver.Id, vehicle.Id, 20m);
        var cancelled = await Data.RideAsync(admin, companyId: company.Id);
        await admin.PostAsync($"/api/rides/{cancelled.Id}/cancel", JsonContent(new { reason = "test" })).Ok();

        var month = DateTime.Now.ToString("yyyy-MM");
        var statement = await admin.GetJsonAsync<JsonElement>($"/api/statements/{company.Id}?month={month}");
        var lines = statement.GetProperty("lines").EnumerateArray().ToList();

        Assert.Equal(2, lines.Count); // the cancelled ride isn't billed
        Assert.Equal(32.50m, statement.GetProperty("total").GetDecimal());
        Assert.Contains(lines, l => l.GetProperty("rideId").GetInt64() == archivedRide.Id && l.GetProperty("archived").GetBoolean());
        Assert.Contains(lines, l => l.GetProperty("rideId").GetInt64() == liveRide.Id && !l.GetProperty("archived").GetBoolean());

        var summary = await admin.GetJsonAsync<JsonElement>($"/api/statements?month={month}&delayedOnly=true");
        var row = summary.EnumerateArray().Single(s => s.GetProperty("companyId").GetInt32() == company.Id);
        Assert.Equal(2, row.GetProperty("rides").GetInt32());

        var file = await admin.GetAsync($"/api/statements/{company.Id}/xlsx?month={month}");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        using var wb = new XLWorkbook(await file.Content.ReadAsStreamAsync());
        var ws = wb.Worksheets.Single();
        var total = ws.CellsUsed().Single(c => c.GetString() == "Total").WorksheetRow();
        Assert.Equal(32.50, total.Cell(14).GetDouble(), 2);

        var all = await admin.GetAsync($"/api/statements/xlsx?month={month}");
        using var allWb = new XLWorkbook(await all.Content.ReadAsStreamAsync());
        Assert.Equal("Summary", allWb.Worksheets.First().Name);
        Assert.True(allWb.Worksheets.Count >= 2);
    }

    [Fact]
    public async Task Dispatchers_cant_see_statements()
    {
        var (_, token) = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client(token).GetAsync("/api/statements")).StatusCode);
    }

    private static StringContent JsonContent(object body) =>
        new(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
}
