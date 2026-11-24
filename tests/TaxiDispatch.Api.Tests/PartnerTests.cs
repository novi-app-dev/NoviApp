using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Internal partner (driver firm) and external partner (hotel) users and the partner portal API.</summary>
[Collection(ApiCollection.Name)]
public class PartnerTests(ApiFactory api)
{
    private const int InternalPartnerRole = 4, ExternalPartnerRole = 5;

    private async Task<IdDto> CompanyAsync(string type, int? tariffId = null, int? paymentTypeId = null) =>
        await api.Client(api.AdminToken).PostJsonAsync<IdDto>("/api/companies", new
        {
            name = $"{type} {Data.Next()}", companyType = type, delayedPayment = false, discountPercent = 10,
            defaultTariffId = tariffId, defaultPaymentTypeId = paymentTypeId,
        });

    private async Task<(int Id, string Name, HttpClient Client)> PartnerAsync(int roleId, int companyId, bool canSeeRides = false)
    {
        var name = "p" + Guid.NewGuid().ToString("N")[..10];
        var user = await api.Client(api.AdminToken).PostJsonAsync<IdDto>("/api/users", new
        {
            username = name, fullName = name, password = "test-password", roleId, companyId, partnerCanSeeRides = canSeeRides,
        });
        return (user.Id, name, api.Client(await api.LoginAsync(name, "test-password")));
    }

    [Fact]
    public async Task Partner_users_need_a_company_of_the_matching_type()
    {
        var admin = api.Client(api.AdminToken);
        var external = await CompanyAsync("External");
        var internalFirm = await CompanyAsync("Internal");
        object User(int roleId, int? companyId) => new
        {
            username = "x" + Guid.NewGuid().ToString("N")[..10], fullName = "X", password = "test-password", roleId, companyId,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users", User(ExternalPartnerRole, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users", User(ExternalPartnerRole, internalFirm.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users", User(InternalPartnerRole, external.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/users", User(3, external.Id))).StatusCode);

        // "may see rides" is only kept for internal partners
        var created = await admin.PostJsonAsync<JsonElement>("/api/users", new
        {
            username = "x" + Guid.NewGuid().ToString("N")[..10], fullName = "X", password = "test-password",
            roleId = ExternalPartnerRole, companyId = external.Id, partnerCanSeeRides = true,
        });
        Assert.Equal(external.Id, created.GetProperty("companyId").GetInt32());
        Assert.False(created.GetProperty("partnerCanSeeRides").GetBoolean());
    }

    [Fact]
    public async Task External_partner_orders_edits_cancels_and_sees_only_its_rides()
    {
        var staff = api.Client((await api.NewUserAsync()).Token);
        var hotel = await CompanyAsync("External", api.TariffId, paymentTypeId: 2);
        var other = await CompanyAsync("External");
        var (_, _, partner) = await PartnerAsync(ExternalPartnerRole, hotel.Id);

        var me = await partner.GetJsonAsync<JsonElement>("/api/partner/me");
        Assert.True(me.GetProperty("canOrder").GetBoolean());

        // tariff / payment / company always from the company, whatever is sent
        var ride = await partner.PostJsonAsync<JsonElement>("/api/partner/rides", new
        {
            pickupAddress = "Hotel lobby", pickupLat = 46.05m, pickupLng = 14.5m, passengerName = "Guest 12",
            companyId = other.Id, tariffId = 999999, paymentTypeId = 1,
        });
        var id = ride.GetProperty("id").GetInt64();
        Assert.Equal("Web", ride.GetProperty("source").GetString());
        var full = await staff.GetJsonAsync<JsonElement>($"/api/rides/{id}");
        Assert.Equal(hotel.Id, full.GetProperty("companyId").GetInt32());
        Assert.Equal(2, full.GetProperty("paymentTypeId").GetInt32());
        Assert.Equal(10m, full.GetProperty("discountPercent").GetDecimal());

        // another company's ride is invisible
        var foreign = await Data.RideAsync(staff, other.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await partner.GetAsync($"/api/partner/rides/{foreign.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await partner.PostAsJsonAsync($"/api/partner/rides/{foreign.Id}/cancel", new { })).StatusCode);
        var open = await partner.GetJsonAsync<Paged<JsonElement>>("/api/partner/rides?open=true");
        Assert.Equal([id], open.Items.Select(r => r.GetProperty("id").GetInt64()).ToList());
        var all = await partner.GetJsonAsync<Paged<JsonElement>>("/api/partner/rides");
        Assert.Equal([id], all.Items.Select(r => r.GetProperty("id").GetInt64()).ToList());

        // edit while ordered, not once a car is sent
        await partner.PutAsJsonAsync($"/api/partner/rides/{id}", new { pickupAddress = "Hotel back door", passengerName = "Guest 14" }).Ok();
        Assert.Equal("Hotel back door", (await partner.GetJsonAsync<JsonElement>($"/api/partner/rides/{id}")).GetProperty("pickupAddress").GetString());
        var vehicle = await Data.VehicleAsync(api.Client(api.AdminToken));
        var driver = await Data.DriverAsync(api.Client(api.AdminToken), vehicle.Id);
        await staff.PostAsJsonAsync($"/api/rides/{id}/assign", new { driverId = driver.Id, vehicleId = vehicle.Id }).Ok();
        Assert.Equal(HttpStatusCode.Conflict, (await partner.PutAsJsonAsync($"/api/partner/rides/{id}", new { pickupAddress = "X" })).StatusCode);

        // cancel while a car is on the way, not with the passenger in the car
        await partner.PostAsJsonAsync($"/api/partner/rides/{id}/cancel", new { reason = "Guest left" }).Ok();
        Assert.Equal("Cancelled", (await staff.GetJsonAsync<JsonElement>($"/api/rides/{id}")).GetProperty("status").GetString());
        var second = (await partner.PostJsonAsync<JsonElement>("/api/partner/rides", new { pickupAddress = "Hotel" })).GetProperty("id").GetInt64();
        await staff.PostAsJsonAsync($"/api/rides/{second}/assign", new { driverId = driver.Id, vehicleId = vehicle.Id }).Ok();
        await staff.PostAsync($"/api/rides/{second}/pickup", null).Ok();
        Assert.Equal(HttpStatusCode.Conflict, (await partner.PostAsJsonAsync($"/api/partner/rides/{second}/cancel", new { })).StatusCode);
    }

    [Fact]
    public async Task Partners_get_no_staff_endpoints()
    {
        var hotel = await CompanyAsync("External");
        var (_, _, partner) = await PartnerAsync(ExternalPartnerRole, hotel.Id);
        foreach (var url in new[] { "/api/rides", "/api/rides/open", "/api/drivers", "/api/companies", "/api/units" })
            Assert.Equal(HttpStatusCode.Forbidden, (await partner.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await partner.GetAsync("/api/partner/drivers")).StatusCode);
        // own account and the order form's helpers work
        await partner.GetAsync("/api/auth/me").Ok();
        await partner.GetAsync("/api/ride-statuses").Ok();
        await partner.GetAsync("/api/settings/prebook").Ok();

        // staff get nothing from the partner API
        var staff = api.Client((await api.NewUserAsync()).Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/partner/me")).StatusCode);
    }

    [Fact]
    public async Task Internal_partner_sees_its_drivers_vehicles_and_rides_only_when_allowed()
    {
        var admin = api.Client(api.AdminToken);
        var staff = api.Client((await api.NewUserAsync()).Token);
        var firm = await CompanyAsync("Internal");
        var vehicle = await admin.PostJsonAsync<IdDto>("/api/vehicles", new
        {
            registration = $"LJ P{Data.Next()}", vehicleNumber = $"P{Data.Next()}", make = "Skoda", model = "Superb", seats = 4, companyId = firm.Id,
        });
        var driver = await admin.PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "Firm", surname = $"Driver{Data.Next()}", phone = Data.Phone(), companyId = firm.Id, defaultVehicleId = vehicle.Id,
        });
        var outsiderVehicle = await Data.VehicleAsync(admin);
        var outsider = await Data.DriverAsync(admin);
        // a vehicle without a company counts when it is a firm driver's default vehicle
        var driversCar = await Data.VehicleAsync(admin);
        await admin.PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "Firm", surname = $"Second{Data.Next()}", phone = Data.Phone(), companyId = firm.Id, defaultVehicleId = driversCar.Id,
        });

        var (userId, name, partner) = await PartnerAsync(InternalPartnerRole, firm.Id);
        var drivers = (await partner.GetJsonAsync<List<JsonElement>>("/api/partner/drivers")).Select(d => d.GetProperty("id").GetInt32()).ToList();
        Assert.Equal(2, drivers.Count);
        Assert.Contains(driver.Id, drivers);
        Assert.DoesNotContain(outsider.Id, drivers);
        var vehicles = (await partner.GetJsonAsync<List<JsonElement>>("/api/partner/vehicles")).Select(v => v.GetProperty("id").GetInt32()).Order().ToList();
        Assert.Equal(new[] { vehicle.Id, driversCar.Id }.Order().ToList(), vehicles);
        await partner.GetAsync("/api/partner/units").Ok();
        Assert.Equal(HttpStatusCode.Forbidden, (await partner.PostAsJsonAsync("/api/partner/rides", new { pickupAddress = "X" })).StatusCode);

        // rides: 403 until the admin allows it, then only rides driven by the firm's drivers
        var mine = await Data.RideAsync(staff);
        await staff.PostAsJsonAsync($"/api/rides/{mine.Id}/assign", new { driverId = driver.Id, vehicleId = vehicle.Id }).Ok();
        var theirs = await Data.RideAsync(staff);
        await staff.PostAsJsonAsync($"/api/rides/{theirs.Id}/assign", new { driverId = outsider.Id, vehicleId = outsiderVehicle.Id }).Ok();
        Assert.Equal(HttpStatusCode.Forbidden, (await partner.GetAsync("/api/partner/rides")).StatusCode);

        await admin.PutAsJsonAsync($"/api/users/{userId}", new
        {
            username = name, fullName = name, roleId = InternalPartnerRole, companyId = firm.Id, partnerCanSeeRides = true,
        }).Ok();
        var open = await partner.GetJsonAsync<Paged<JsonElement>>("/api/partner/rides?open=true");
        Assert.Equal([mine.Id], open.Items.Select(r => r.GetProperty("id").GetInt64()).ToList());
        Assert.Equal(JsonValueKind.Null, open.Items[0].GetProperty("passengerPhone").ValueKind);
    }

    [Fact]
    public async Task External_partner_sees_its_monthly_statements()
    {
        var admin = api.Client(api.AdminToken);
        var staff = api.Client((await api.NewUserAsync()).Token);
        var hotel = await CompanyAsync("External");
        var other = await CompanyAsync("External");
        var vehicle = await Data.VehicleAsync(admin);
        var driver = await Data.DriverAsync(admin, vehicle.Id);
        var mine = await Data.RideAsync(staff, hotel.Id);
        await Data.CompleteAsync(staff, mine.Id, driver.Id, vehicle.Id, 23.5m);
        var foreign = await Data.RideAsync(staff, other.Id);
        await Data.CompleteAsync(staff, foreign.Id, driver.Id, vehicle.Id, 99m);
        await Data.RideAsync(staff, hotel.Id); // still open: not on a statement

        var (_, _, partner) = await PartnerAsync(ExternalPartnerRole, hotel.Id);
        var months = await partner.GetJsonAsync<List<JsonElement>>("/api/partner/statements");
        var current = Assert.Single(months);
        Assert.True(current.GetProperty("current").GetBoolean());
        Assert.Equal(1, current.GetProperty("rides").GetInt32());
        Assert.Equal(23.5m, current.GetProperty("total").GetDecimal());

        var month = $"{current.GetProperty("year").GetInt32()}-{current.GetProperty("month").GetInt32():00}";
        var statement = await partner.GetJsonAsync<JsonElement>($"/api/partner/statements/{month}");
        Assert.Equal([mine.Id], statement.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("rideId").GetInt64()).ToList());
        var xlsx = await partner.GetAsync($"/api/partner/statements/{month}/xlsx");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.BadRequest, (await partner.GetAsync("/api/partner/statements/2026-13")).StatusCode);

        // driver firms don't get statements
        var (_, _, firm) = await PartnerAsync(InternalPartnerRole, (await CompanyAsync("Internal")).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await firm.GetAsync("/api/partner/statements")).StatusCode);
    }

    [Fact]
    public async Task Token_stops_working_when_the_role_changes()
    {
        var admin = api.Client(api.AdminToken);
        var hotel = await CompanyAsync("External");
        var (userId, name, partner) = await PartnerAsync(ExternalPartnerRole, hotel.Id);
        await partner.GetAsync("/api/partner/me").Ok();
        await admin.PutAsJsonAsync($"/api/users/{userId}", new { username = name, fullName = name, roleId = 3 }).Ok();
        Assert.Equal(HttpStatusCode.Unauthorized, (await partner.GetAsync("/api/partner/me")).StatusCode);
    }
}
