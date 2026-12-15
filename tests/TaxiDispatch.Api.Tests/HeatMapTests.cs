using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Tests;

/// <summary>Driver heat map: hexagon grid, demand (past weeks + waiting orders) against free cars, admin switch.</summary>
[Collection(ApiCollection.Name)]
public class HeatMapTests(ApiFactory api)
{
    private HttpClient Staff => api.Client(api.AdminToken);

    [Fact]
    public void Hex_grid_cells_round_trip_and_points_go_to_the_nearest_centre()
    {
        var grid = new HexGrid(500);
        var rnd = new Random(7);
        for (var i = 0; i < 2000; i++)
        {
            double lat = 45.9 + rnd.NextDouble() * 0.4, lng = 14.3 + rnd.NextDouble() * 0.5;
            var (q, r) = grid.Cell(lat, lng);
            Assert.Equal((q, r), grid.Cell(grid.Center(q, r).Lat, grid.Center(q, r).Lng));
            // no neighbour's centre is nearer than the own cell's centre
            var own = Meters((lat, lng), grid.Center(q, r));
            foreach (var (dq, dr) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, -1), (-1, 1) })
                Assert.True(own <= Meters((lat, lng), grid.Center(q + dq, r + dr)) + 0.01);
            Assert.True(own <= 500 / Math.Sqrt(3) + 1);   // within the hexagon's corner distance
        }
        // neighbours share two corners
        var a = grid.Corners(10, 10).Select(Round).ToHashSet();
        Assert.Equal(2, grid.Corners(11, 10).Select(Round).Count(a.Contains));

        static (double, double) Round((double Lat, double Lng) p) => (Math.Round(p.Lat, 7), Math.Round(p.Lng, 7));
        static double Meters((double Lat, double Lng) p, (double Lat, double Lng) c) =>
            Math.Sqrt(Math.Pow((p.Lat - c.Lat) * 110_574, 2) + Math.Pow((p.Lng - c.Lng) * 111_320 * Math.Cos(46 * Math.PI / 180), 2));
    }

    [Fact]
    public async Task Busy_areas_follow_orders_and_free_cars_cool_them_down()
    {
        var app = await DriverAppAsync();
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await Staff.GetAsync("/api/driver/heatmap")).StatusCode);   // drivers only
        Assert.False((await app.GetJsonAsync<JsonElement>("/api/driver/settings")).GetProperty("heatMap").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await app.GetAsync("/api/driver/heatmap")).StatusCode);    // off by default
        // the dispatcher map has its own endpoint: any staff, whatever the driver app switch says; not for drivers
        Assert.Equal(500, (await dispatcher.GetJsonAsync<JsonElement>("/api/units/heatmap")).GetProperty("cellMeters").GetDouble());
        Assert.Equal(HttpStatusCode.Forbidden, (await app.GetAsync("/api/units/heatmap")).StatusCode);

        // two spots far from everything else (Pohorje), unique per run
        var off = Data.Next() % 500 * 0.02;
        decimal pastLat = 46.50m + (decimal)off, waitLat = 46.53m + (decimal)off, lng = 15.40m;

        // A: 3 orders a week ago at this time (cancelled: still demand) → expected 3 / 8 weeks, warm
        var ids = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            var ride = await dispatcher.PostJsonAsync<RideDto>("/api/rides", new { source = "Phone", pickupAddress = "Past spot", pickupLat = pastLat, pickupLng = lng });
            await dispatcher.PostAsJsonAsync($"/api/rides/{ride.Id}/cancel", new { reason = "test" }).Ok();
            ids.Add(ride.Id);
        }
        using (var scope = api.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TaxiDbContext>().Database.ExecuteSqlRawAsync(
                $"UPDATE rides SET created_at = created_at - interval '7 days', cancelled_at = cancelled_at - interval '7 days' WHERE id IN ({string.Join(",", ids)})");
        // B: 3 orders waiting for a car now → 2 each
        for (var i = 0; i < 3; i++)
            await dispatcher.PostJsonAsync<RideDto>("/api/rides", new { source = "Phone", pickupAddress = "Waiting spot", pickupLat = waitLat, pickupLng = lng });

        try
        {
            await Staff.PutAsJsonAsync("/api/settings/driver-app", new { showStands = true, showZones = true, heatMap = true }).Ok();
            Assert.True((await app.GetJsonAsync<JsonElement>("/api/driver/settings")).GetProperty("heatMap").GetBoolean());
            var grid = new HexGrid(500);
            var tracker = api.Services.GetRequiredService<UnitTracker>();
            tracker.Update([]);

            var map = await app.GetJsonAsync<JsonElement>("/api/driver/heatmap");
            Assert.Equal(500, map.GetProperty("cellMeters").GetDouble());
            Assert.Equal(1, LevelAt(map, grid, pastLat, lng));
            Assert.Equal(3, LevelAt(map, grid, waitLat, lng));
            Assert.Null(LevelAt(map, grid, waitLat + 0.01m, lng));   // the cell next door has no orders

            // 5 free cars in the waiting cell: 6 / (1 + 5) = 1 → hot instead of very hot; busy cars don't count
            tracker.Update([.. Enumerable.Range(0, 5).Select(i => new UnitMarker(9000 + i, $"H{i}", (double)waitLat, (double)lng, 0, 0, 0, null)),
                new UnitMarker(9100, "H-busy", (double)waitLat, (double)lng, 0, 2, 0, null)]);
            Assert.Equal(2, LevelAt(await app.GetJsonAsync<JsonElement>("/api/driver/heatmap"), grid, waitLat, lng));
        }
        finally
        {
            api.Services.GetRequiredService<UnitTracker>().Update([]);
            await Staff.PutAsJsonAsync("/api/settings/driver-app", new { showStands = true, showZones = true, heatMap = false }).Ok();
        }
    }

    private static int? LevelAt(JsonElement map, HexGrid grid, decimal lat, decimal lng)
    {
        var (q, r) = grid.Cell((double)lat, (double)lng);
        var c = grid.Center(q, r);
        return map.GetProperty("cells").EnumerateArray()
            .Where(x => Math.Abs(x.GetProperty("lat").GetDouble() - c.Lat) < 1e-5 && Math.Abs(x.GetProperty("lng").GetDouble() - c.Lng) < 1e-5)
            .Select(x => (int?)x.GetProperty("level").GetInt32()).FirstOrDefault();
    }

    private async Task<HttpClient> DriverAppAsync()
    {
        var phone = Data.Phone();
        await Staff.PostJsonAsync<IdDto>("/api/drivers", new { name = "Heat", surname = $"Map{Data.Next()}", driverNumber = $"H{Data.Next()}", phone, password = "heat-pin-1" });
        var login = await api.Client().PostAsJsonAsync("/api/driver/login", new { phone, password = "heat-pin-1" });
        login.EnsureSuccessStatusCode();
        return api.Client((await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!);
    }
}
