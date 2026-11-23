using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Tests;

/// <summary>GET /api/units/route: one car's saved positions in a period (map window route view).</summary>
[Collection(ApiCollection.Name)]
public class CarRouteTests(ApiFactory api)
{
    [Fact]
    public async Task Route_returns_one_cars_positions_in_the_period_oldest_first()
    {
        var day = DateTime.UtcNow.Date.AddDays(-2);
        var car = $"R{Data.Next()}";
        var other = $"R{Data.Next()}";
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
            // the poller creates the daily partitions; it is off in tests
            var name = $"unit_positions_{day:yyyy_MM_dd}";
            var from = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var to = day.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
#pragma warning disable EF1002
            await db.Database.ExecuteSqlRawAsync(
                $"CREATE TABLE IF NOT EXISTS {name} PARTITION OF unit_positions FOR VALUES FROM ('{from} 00:00:00+00') TO ('{to} 00:00:00+00')");
#pragma warning restore EF1002
            UnitPosition At(string title, int minute, decimal lat, short status) => new()
            {
                RecordedAt = day.AddHours(10).AddMinutes(minute), FeedUnitId = 1, UnitTitle = title, Lat = lat, Lng = 14.5m,
                Heading = 0, Status = status,
            };
            db.UnitPositions.AddRange(At(car, 30, 46.03m, 2), At(car, 0, 46.01m, 0), At(car, 10, 46.02m, 0),
                At(car, 200, 46.09m, 3), At(other, 5, 45.9m, 0));
            await db.SaveChangesAsync();
        }

        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        string Url(string c, DateTime f, DateTime t) =>
            $"/api/units/route?car={c}&from={f:yyyy-MM-ddTHH:mm:ssZ}&to={t:yyyy-MM-ddTHH:mm:ssZ}";
        var start = day.AddHours(9);
        var end = day.AddHours(11);

        var points = await dispatcher.GetJsonAsync<JsonElement>(Url(car.ToLower(), start, end));   // lower case finds it too
        Assert.Equal([46.01m, 46.02m, 46.03m], points.EnumerateArray().Select(p => p.GetProperty("lat").GetDecimal()).ToArray());
        Assert.Equal(2, points[2].GetProperty("status").GetInt32());
        Assert.Empty((await dispatcher.GetJsonAsync<JsonElement>(Url("NOPE", start, end))).EnumerateArray());

        Assert.Equal(HttpStatusCode.BadRequest, (await dispatcher.GetAsync(Url(car, end, start))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dispatcher.GetAsync(Url(car, start, start.AddHours(25)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await dispatcher.GetAsync(Url(car, DateTime.UtcNow.AddDays(-40), DateTime.UtcNow.AddDays(-40).AddHours(1)))).StatusCode);
    }
}
