using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Geo;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// Tells chat customers what happens to their ride (user's choices): car assigned (plate, car, driver, minutes away),
/// car arrived (its feed position within <see cref="ArrivedMeters"/> of the pickup), picked up, finished (price + rating
/// stars), cancelled by the dispatcher, no-show. Compares each chat ride's status with the one last told, so it catches
/// every way a ride changes (dispatcher, driver app, partner portal, timeouts) and each update goes out once.
/// </summary>
public class ChatRideWatcher(TaxiDbContext db, ChatBotStore store, ChatBotEngine engine, UnitTracker tracker, OsrmClient osrm,
    RideTracking tracking, ILogger<ChatRideWatcher> log)
{
    public const double ArrivedMeters = 100;

    private static readonly string[] Finished =
        [ToDb(RideStatus.Completed), ToDb(RideStatus.Cancelled), ToDb(RideStatus.NoShow), ToDb(RideStatus.Deleted)];

    /// <summary>One round over the chats with an unfinished ride; returns how many messages were sent.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var sessions = await db.ChatSessions.Include(s => s.Ride)
            .Where(s => s.RideId != null && (s.LastStatusSent == null || !Finished.Contains(s.LastStatusSent)))
            .ToListAsync(ct);
        if (sessions.Count == 0) return 0;
        var bots = new Dictionary<ChatChannel, ChatBotConfig?>();
        var sent = 0;
        foreach (var s in sessions)
        {
            if (s.Ride is not { } ride) continue;
            if (!bots.TryGetValue(s.Channel, out var bot)) bots[s.Channel] = bot = await store.GetAsync(s.Channel, ct);
            ChatReply? reply;
            try { reply = await NextAsync(s, ride, ct); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Chat bot: status update for ride {RideId} failed", ride.Id);
                continue;
            }
            s.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            // a switched-off bot sends nothing, but the status still counts as told (no old news when it is back on)
            if (reply is null || bot is not { Ready: true }) continue;
            await engine.SendAsync(bot, s.ChatId, reply, ct);
            sent++;
        }
        return sent;
    }

    /// <summary>The message the ride's state calls for now (and the session updated), or null.</summary>
    private async Task<ChatReply?> NextAsync(ChatSession s, Ride r, CancellationToken ct)
    {
        var lang = s.Language;
        // an offer the driver hasn't confirmed yet is still "looking for a car" for the customer
        var status = r.Status == RideStatus.Assigning ? RideStatus.Ordered : r.Status;
        var now = ToDb(status);
        var last = s.LastStatusSent;
        var cancelButton = new List<ChatButton> { new(BotTexts.T(lang, "Cancel ride"), "cancelride") };

        switch (status)
        {
            case RideStatus.Ordered when last == ToDb(RideStatus.Assigned):
                s.LastStatusSent = now;
                s.ArrivedSentAt = null;
                return new ChatReply(BotTexts.T(lang, "The car had to be changed. We're looking for another one."), cancelButton, Language: lang);

            case RideStatus.Assigned when last != now:
            {
                s.LastStatusSent = now;
                s.ArrivedSentAt = null;
                var car = await CarAsync(r, ct);
                var parts = new List<string> { ChatBotEngine.Plate(car?.Registration) };
                if (car is not null && $"{car.Make} {car.Model}".Trim() is { Length: > 0 } makeModel) parts.Add(makeModel);
                if (car?.Driver is { Length: > 0 } driver) parts.Add(BotTexts.T(lang, "driver {0}", driver));
                var text = BotTexts.T(lang, "A car is on the way: {0}.", string.Join(", ", parts.Where(p => p.Length > 0)));
                if (await MinutesAwayAsync(car?.Position, r, ct) is { } min)
                    text += " " + BotTexts.T(lang, "Arriving in about {0} min.", Math.Max(1, min));
                if (tracking.Link(r.Id, lang) is { } link) text += "\n\n" + BotTexts.T(lang, "See where your car is: {0}", link);
                return new ChatReply(text, cancelButton, Language: lang);
            }

            case RideStatus.Assigned when s.ArrivedSentAt is null:
            {
                // the driver tapped Arrived in the app, or the car's position is at the pickup
                var car = await CarAsync(r, ct);
                if (r.ArrivedAt is null && (car?.Position is not { } pos || r is not { PickupLat: { } lat, PickupLng: { } lng }
                    || Meters(pos, new GeoPoint((double)lat, (double)lng)) > ArrivedMeters))
                    return null;
                s.ArrivedSentAt = DateTime.UtcNow;
                return new ChatReply(BotTexts.T(lang, "Your taxi {0} is here.", ChatBotEngine.Plate(car?.Registration)), Language: lang);
            }

            case RideStatus.PickedUp when last != now:
                s.LastStatusSent = now;
                return new ChatReply(BotTexts.T(lang, "Have a nice ride!"), Language: lang);

            case RideStatus.Completed:
                s.LastStatusSent = now;
                s.State = ChatState.NeedPickup;
                var stars = Enumerable.Range(RideRating.MinStars, RideRating.MaxStars).Select(n => new ChatButton(n + "★", "rate:" + n)).ToList();
                return new ChatReply(r.FinalPrice is { } price
                    ? BotTexts.T(lang, "Thank you for riding with us. Price: {0}. How was the ride?", BotTexts.Money(price, lang))
                    : BotTexts.T(lang, "Thank you for riding with us. How was the ride?"), stars, Language: lang);

            case RideStatus.Cancelled:
                s.LastStatusSent = now;
                s.State = ChatState.NeedPickup;
                return new ChatReply(BotTexts.T(lang, "Your ride is cancelled. Write any time to order a taxi again."), Language: lang);

            case RideStatus.NoShow:
                s.LastStatusSent = now;
                s.State = ChatState.NeedPickup;
                return new ChatReply(BotTexts.T(lang, "The driver waited but couldn't find you, so the order is closed. Write any time to order again."),
                    Language: lang);

            case RideStatus.Deleted:
                s.LastStatusSent = now;
                return null;
        }
        return null;
    }

    private record Car(string? Registration, string? Make, string? Model, string? Driver, GeoPoint? Position);

    /// <summary>The ride's car, its driver's first name and its live feed position (vehicle_number = feed title).</summary>
    private async Task<Car?> CarAsync(Ride r, CancellationToken ct)
    {
        if (r.VehicleId is not { } vehicleId) return null;
        var v = await db.Vehicles.AsNoTracking().Where(x => x.Id == vehicleId)
            .Select(x => new { x.Registration, x.Make, x.Model, x.VehicleNumber }).FirstOrDefaultAsync(ct);
        if (v is null) return null;
        var driver = r.DriverId is { } driverId
            ? await db.Drivers.Where(d => d.Id == driverId).Select(d => d.Name).FirstOrDefaultAsync(ct)
            : null;
        var unit = v.VehicleNumber is null ? null : tracker.Current.Units.FirstOrDefault(u => u.Title == v.VehicleNumber);
        return new Car(v.Registration, v.Make, v.Model, Infrastructure.TextCase.Nice(driver, "sl"),
            unit is null ? null : new GeoPoint(unit.Lat, unit.Lng));
    }

    private async Task<int?> MinutesAwayAsync(GeoPoint? car, Ride r, CancellationToken ct) =>
        car is not null && r is { PickupLat: { } lat, PickupLng: { } lng }
            ? (await osrm.RouteAsync(car, new GeoPoint((double)lat, (double)lng), ct: ct))?.DurationMin
            : null;

    /// <summary>Great-circle distance in metres.</summary>
    public static double Meters(GeoPoint a, GeoPoint b)
    {
        const double r = 6371000;
        var dLat = (b.Lat - a.Lat) * Math.PI / 180;
        var dLng = (b.Lng - a.Lng) * Math.PI / 180;
        var h = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(a.Lat * Math.PI / 180) * Math.Cos(b.Lat * Math.PI / 180) * Math.Pow(Math.Sin(dLng / 2), 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    private static string ToDb(RideStatus s) => ChatBotEngine.ToDb(s);
}

/// <summary>Runs <see cref="ChatRideWatcher"/> every 5 s (Bots:Watcher = false turns it off, e.g. in tests).</summary>
public class ChatRideWatcherService(IServiceScopeFactory scopes, IConfiguration config, ILogger<ChatRideWatcherService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("Bots:Watcher", true)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ChatRideWatcher>().RunAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Chat bot status updates failed");
            }
        }
    }
}
