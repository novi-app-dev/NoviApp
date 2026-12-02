using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>
/// Payment breakdown saved on completion (full price, discount, VAT, commission), drivers on a fixed monthly payment,
/// and the rides list totals / Excel / PDF export.
/// </summary>
[Collection(ApiCollection.Name)]
public class RidePaymentTests(ApiFactory api)
{
    private HttpClient Admin => api.Client(api.AdminToken);

    private async Task<(int DriverId, int VehicleId)> DriverAsync(object? terms = null, int? companyId = null)
    {
        var vehicle = await Data.VehicleAsync(Admin);
        var body = new Dictionary<string, object?>
        {
            ["name"] = "Pay", ["surname"] = $"Driver{Data.Next()}", ["phone"] = Data.Phone(), ["defaultVehicleId"] = vehicle.Id,
            ["companyId"] = companyId,
        };
        if (terms is not null)
            foreach (var p in terms.GetType().GetProperties()) body[p.Name] = p.GetValue(terms);
        var driver = await Admin.PostJsonAsync<IdDto>("/api/drivers", body);
        return (driver.Id, vehicle.Id);
    }

    private static async Task CompleteAsync(HttpClient staff, long rideId, int driverId, int vehicleId, object complete)
    {
        await staff.PostAsJsonAsync($"/api/rides/{rideId}/assign", new { driverId, vehicleId }).Ok();
        await staff.PostAsync($"/api/rides/{rideId}/pickup", null).Ok();
        await staff.PostAsJsonAsync($"/api/rides/{rideId}/complete", complete).Ok();
    }

    private async Task<JsonElement> RideAsync(HttpClient staff, long id) =>
        await staff.GetJsonAsync<JsonElement>($"/api/rides/{id}");

    private static decimal? Dec(JsonElement e, string name) =>
        e.GetProperty(name).ValueKind == JsonValueKind.Null ? null : e.GetProperty(name).GetDecimal();

    [Fact]
    public async Task Tariff_price_with_company_discount_saves_full_price_discount_vat_and_driver_commission()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var company = await Admin.PostJsonAsync<IdDto>("/api/companies", new
        {
            name = $"Discount {Data.Next()}", companyType = "External", delayedPayment = false, discountPercent = 10,
        });
        var (driverId, vehicleId) = await DriverAsync(new { commissionPercent = 20m });
        var ride = await Data.RideAsync(staff, company.Id);
        // City tariff (test default): 2.50 + 10 km × 1.20 = 14.50, −10 % = 13.05 → 13.10
        await CompleteAsync(staff, ride.Id, driverId, vehicleId, new { finalDistanceKm = 10m, waitMinutes = 0 });

        var r = await RideAsync(staff, ride.Id);
        Assert.Equal(13.10m, Dec(r, "finalPrice"));
        Assert.Equal(14.50m, Dec(r, "fullPrice"));
        Assert.Equal(1.40m, Dec(r, "discountAmount"));
        Assert.Equal(9.5m, Dec(r, "vatPercent"));
        Assert.Equal(11.96m, Dec(r, "netPrice")); // 13.10 / 1.095
        Assert.Equal(1.14m, Dec(r, "vatAmount"));
        Assert.Equal(20m, Dec(r, "commissionPercent"));
        Assert.Equal(2.62m, Dec(r, "commissionAmount"));
        Assert.False(r.GetProperty("driverMonthlyPayment").GetBoolean());
    }

    [Fact]
    public async Task Typed_price_derives_the_full_price_and_a_taxable_company_uses_its_own_vat()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var hotel = await Admin.PostJsonAsync<IdDto>("/api/companies", new
        {
            name = $"Hotel {Data.Next()}", companyType = "External", delayedPayment = true, discountPercent = 10,
            taxableEntity = true, defaultTaxRate = 22m,
        });
        var (driverId, vehicleId) = await DriverAsync(new { commissionPercent = 10m });
        var ride = await Data.RideAsync(staff, hotel.Id);
        await CompleteAsync(staff, ride.Id, driverId, vehicleId, new { finalPrice = 18m });

        var r = await RideAsync(staff, ride.Id);
        Assert.Equal(20m, Dec(r, "fullPrice")); // 18 / 0.9
        Assert.Equal(2m, Dec(r, "discountAmount"));
        Assert.Equal(22m, Dec(r, "vatPercent"));
        Assert.Equal(14.75m, Dec(r, "netPrice")); // 18 / 1.22
        Assert.Equal(3.25m, Dec(r, "vatAmount"));
        Assert.Equal(1.80m, Dec(r, "commissionAmount"));
    }

    [Fact]
    public async Task Monthly_payment_driver_pays_no_commission_and_the_default_comes_from_settings()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var monthly = await DriverAsync(new { monthlyPayment = true, monthlyFee = 350m, commissionPercent = 25m });
        var drivers = await Admin.GetJsonAsync<JsonElement>($"/api/drivers/{monthly.DriverId}");
        Assert.True(drivers.GetProperty("monthlyPayment").GetBoolean());
        Assert.Equal(350m, drivers.GetProperty("monthlyFee").GetDecimal());

        var ride = await Data.RideAsync(staff);
        await CompleteAsync(staff, ride.Id, monthly.DriverId, monthly.VehicleId, new { finalPrice = 40m });
        var r = await RideAsync(staff, ride.Id);
        Assert.True(r.GetProperty("driverMonthlyPayment").GetBoolean());
        Assert.Equal(0m, Dec(r, "commissionPercent"));
        Assert.Equal(0m, Dec(r, "commissionAmount"));
        Assert.Equal(40m, Dec(r, "fullPrice")); // no discount

        var before = (await Admin.GetJsonAsync<JsonElement>("/api/settings/commission")).GetProperty("percent").GetDecimal();
        try
        {
            await Admin.PutAsJsonAsync("/api/settings/commission", new { percent = 15m }).Ok();
            var plain = await DriverAsync();
            var second = await Data.RideAsync(staff);
            await CompleteAsync(staff, second.Id, plain.DriverId, plain.VehicleId, new { finalPrice = 40m });
            var s = await RideAsync(staff, second.Id);
            Assert.Equal(15m, Dec(s, "commissionPercent"));
            Assert.Equal(6m, Dec(s, "commissionAmount"));
        }
        finally
        {
            await Admin.PutAsJsonAsync("/api/settings/commission", new { percent = before }).Ok();
        }
    }

    [Fact]
    public async Task Monthly_fee_needs_the_monthly_option()
    {
        var res = await Admin.PostAsJsonAsync("/api/drivers", new
        {
            name = "Bad", surname = $"Fee{Data.Next()}", phone = Data.Phone(), monthlyPayment = false, monthlyFee = 100m,
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Correcting_the_final_price_keeps_the_frozen_terms_and_recomputes_the_amounts()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var supervisor = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        var (driverId, vehicleId) = await DriverAsync(new { commissionPercent = 20m });
        var ride = await Data.RideAsync(staff);
        await CompleteAsync(staff, ride.Id, driverId, vehicleId, new { finalPrice = 10m });

        // the driver switches to a monthly payment afterwards: the completed ride keeps its 20 %
        var driver = await Admin.GetJsonAsync<JsonElement>($"/api/drivers/{driverId}");
        await Admin.PutAsJsonAsync($"/api/drivers/{driverId}", new
        {
            name = driver.GetProperty("name").GetString(), surname = driver.GetProperty("surname").GetString(),
            phone = driver.GetProperty("phone").GetString(), defaultVehicleId = vehicleId, monthlyPayment = true,
        }).Ok();
        await supervisor.PutAsJsonAsync($"/api/rides/{ride.Id}/final", new { finalPrice = 30m, finalDistanceKm = 12m, waitMinutes = 0 }).Ok();

        var r = await RideAsync(staff, ride.Id);
        Assert.Equal(30m, Dec(r, "fullPrice"));
        Assert.Equal(20m, Dec(r, "commissionPercent"));
        Assert.Equal(6m, Dec(r, "commissionAmount"));
        Assert.False(r.GetProperty("driverMonthlyPayment").GetBoolean());
        Assert.Equal(27.40m, Dec(r, "netPrice")); // 30 / 1.095
    }

    [Fact]
    public async Task Rides_list_totals_and_exports_show_commission_only_to_supervisors_and_driver_firms()
    {
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        var supervisor = api.Client((await api.NewUserAsync(roleId: 2)).Token);
        var firm = await Admin.PostJsonAsync<IdDto>("/api/companies", new
        {
            name = $"Firm {Data.Next()}", companyType = "Internal", delayedPayment = false, discountPercent = 0,
        });
        var (driverId, vehicleId) = await DriverAsync(new { commissionPercent = 10m }, firm.Id);
        foreach (var price in new[] { 20m, 30m })
        {
            var ride = await Data.RideAsync(dispatcher);
            await CompleteAsync(dispatcher, ride.Id, driverId, vehicleId, new { finalPrice = price });
        }
        await Data.RideAsync(dispatcher); // another driver's / no driver's ride: not in the filter below

        var query = $"driverId={driverId}";
        var sup = await supervisor.GetJsonAsync<JsonElement>($"/api/rides/report/totals?{query}");
        Assert.Equal(2, sup.GetProperty("rides").GetInt32());
        Assert.Equal(2, sup.GetProperty("completed").GetInt32());
        Assert.Equal(50m, sup.GetProperty("paid").GetDecimal());
        Assert.Equal(5m, sup.GetProperty("commission").GetDecimal());
        var disp = await dispatcher.GetJsonAsync<JsonElement>($"/api/rides/report/totals?{query}");
        Assert.Equal(50m, disp.GetProperty("paid").GetDecimal());
        Assert.Equal(JsonValueKind.Null, disp.GetProperty("commission").ValueKind);

        var xlsx = await supervisor.GetAsync($"/api/rides/report/xlsx?{query}");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        var bytes = await xlsx.Content.ReadAsByteArrayAsync();
        Assert.Equal("PK", System.Text.Encoding.ASCII.GetString(bytes, 0, 2));
        var pdf = await dispatcher.GetAsync($"/api/rides/report/pdf?{query}");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync(), 0, 4));

        // the driver firm sees its drivers' rides with commission and can export them
        var name = "p" + Guid.NewGuid().ToString("N")[..10];
        await Admin.PostAsJsonAsync("/api/users", new
        {
            username = name, fullName = name, password = "test-password", roleId = 4, companyId = firm.Id, partnerCanSeeRides = true,
        }).Ok();
        var partner = api.Client(await api.LoginAsync(name, "test-password"));
        var pt = await partner.GetJsonAsync<JsonElement>("/api/partner/rides/report/totals");
        Assert.Equal(2, pt.GetProperty("completed").GetInt32());
        Assert.Equal(5m, pt.GetProperty("commission").GetDecimal());
        var list = await partner.GetJsonAsync<JsonElement>("/api/partner/rides");
        Assert.All(list.GetProperty("items").EnumerateArray(), r => Assert.Equal(10m, r.GetProperty("commissionPercent").GetDecimal()));
        Assert.Equal(HttpStatusCode.OK, (await partner.GetAsync("/api/partner/rides/report/xlsx")).StatusCode);
    }
}
