using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Services.Geo;
using TaxiDispatch.Api.Services.Units;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// "Where is my car" page for chat customers (user's request): the link goes out with the car-assigned message.
/// Shows the car's live feed position and the time until it arrives. When the car still has another passenger on
/// board, the route runs first to that passenger's destination (<see cref="LegKind.Other"/>), then to this pickup
/// (<see cref="LegKind.Pickup"/>), each drawn in its own colour. The link is a time-limited Data Protection token
/// over the ride id (<see cref="LinkLifetime"/>); the car is shown only while it is assigned or driving the customer.
/// </summary>
public class RideTracking(TaxiDbContext db, IDataProtectionProvider protection, IConfiguration config, UnitTracker tracker,
    OsrmClient osrm)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(12);

    private ITimeLimitedDataProtector Protector =>
        protection.CreateProtector("TaxiDispatch.RideTracking").ToTimeLimitedDataProtector();

    /// <summary>The page link for this ride; null when App:PublicUrl is not set.</summary>
    public string? Link(long rideId, string lang) => config["App:PublicUrl"] is { Length: > 0 } url
        ? $"{url.TrimEnd('/')}/track?t={Uri.EscapeDataString(Protector.Protect(rideId.ToString(), LinkLifetime))}&lang={lang}"
        : null;

    /// <summary>The ride id in the token; null when it is wrong or expired.</summary>
    public long? RideIdFrom(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        try { return long.TryParse(Protector.Unprotect(token.Trim()), out var id) ? id : null; }
        catch (CryptographicException) { return null; }
    }

    /// <summary>What the page shows now; null = no such ride (archived or wrong id).</summary>
    public async Task<TrackDto?> GetAsync(long rideId, CancellationToken ct = default)
    {
        var r = await db.Rides.AsNoTracking().FirstOrDefaultAsync(x => x.Id == rideId, ct);
        if (r is null) return null;
        var issuer = await db.InvoiceSetup.AsNoTracking()
            .Select(i => new { i.IssuerName, HasLogo = i.Logo != null && i.Logo.Length > 0 }).FirstOrDefaultAsync(ct);
        var pickup = Place(r.PickupAddress, r.PickupLat, r.PickupLng);
        var destination = r.DestinationAddress is null ? null : Place(r.DestinationAddress, r.DestinationLat, r.DestinationLng);
        var dto = new TrackDto(r.Id, Stage(r.Status), r.MailLanguage, issuer?.IssuerName, issuer?.HasLogo ?? false,
            pickup, destination, null, [], null, null, DateTime.UtcNow);
        if (dto.Stage is not (TrackStage.Coming or TrackStage.OnBoard) || r.VehicleId is not { } vehicleId) return dto;

        var v = await db.Vehicles.AsNoTracking().Where(x => x.Id == vehicleId)
            .Select(x => new { x.Registration, x.Make, x.Model, x.Color, x.VehicleNumber }).FirstOrDefaultAsync(ct);
        if (v is null) return dto;
        var driver = r.DriverId is { } driverId
            ? await db.Drivers.Where(d => d.Id == driverId).Select(d => d.Name).FirstOrDefaultAsync(ct)
            : null;
        var unit = tracker.Current.Units.FirstOrDefault(u => u.Title == v.VehicleNumber);
        var car = new TrackCar(ChatBotEngine.Plate(v.Registration), Infrastructure.TextCase.Nice(v.Make, "sl"), Infrastructure.TextCase.Nice(v.Model, "sl"), v.Color,
            Infrastructure.TextCase.Nice(driver, "sl"), unit?.Lat, unit?.Lng, unit?.Heading);
        dto = dto with { Car = car };
        if (dto.Stage == TrackStage.Coming && r.ArrivedAt is not null) return dto with { Stage = TrackStage.Arrived };
        if (unit is null) return dto;   // no live position: car details without a route

        var at = new GeoPoint(unit.Lat, unit.Lng);
        var stops = new List<(LegKind Kind, GeoPoint To)>();
        if (dto.Stage == TrackStage.Coming)
        {
            if (pickup?.Point is not { } p) return dto;
            if (ChatRideWatcher.Meters(at, p) <= ChatRideWatcher.ArrivedMeters) return dto with { Stage = TrackStage.Arrived };
            // the car still drives someone else: first to that passenger's destination
            var other = await db.Rides.AsNoTracking()
                .Where(x => x.VehicleId == vehicleId && x.Id != r.Id && x.Status == RideStatus.PickedUp
                            && x.DestinationLat != null && x.DestinationLng != null)
                .OrderByDescending(x => x.PickedUpAt)
                .Select(x => new { x.DestinationLat, x.DestinationLng }).FirstOrDefaultAsync(ct);
            if (other is not null) stops.Add((LegKind.Other, new GeoPoint((double)other.DestinationLat!, (double)other.DestinationLng!)));
            stops.Add((LegKind.Pickup, p));
        }
        else if (destination?.Point is { } d) stops.Add((LegKind.Destination, d));

        var legs = new List<TrackLeg>();
        var from = at;
        foreach (var (kind, to) in stops)
        {
            var route = await osrm.RouteAsync(from, to, shape: true, ct);
            legs.Add(route is { Shape: { Count: > 1 } line }
                ? new TrackLeg(kind, line, route.DurationMin, route.DistanceKm, true)
                // routing down: a straight dashed line, no time
                : new TrackLeg(kind, [[from.Lat, from.Lng], [to.Lat, to.Lng]], null, null, false));
            from = to;
        }
        int? minutes = legs.Count > 0 && legs.All(l => l.Minutes is not null) ? Math.Max(1, legs.Sum(l => l.Minutes!.Value)) : null;
        return dto with { Legs = legs, Minutes = minutes, ArriveAt = minutes is { } m ? DateTime.UtcNow.AddMinutes(m) : null };
    }

    private static TrackStage Stage(RideStatus s) => s switch
    {
        RideStatus.Ordered or RideStatus.Assigning => TrackStage.Searching,
        RideStatus.Assigned => TrackStage.Coming,
        RideStatus.PickedUp => TrackStage.OnBoard,
        RideStatus.Completed => TrackStage.Finished,
        _ => TrackStage.Cancelled,
    };

    private static TrackPlace? Place(string? address, decimal? lat, decimal? lng) =>
        lat is null || lng is null ? null : new TrackPlace(address ?? "", (double)lat, (double)lng);
}

/// <summary>Searching = no car yet (an unconfirmed offer too), Coming = car on the way, Arrived = car within 100 m.</summary>
public enum TrackStage { Searching, Coming, Arrived, OnBoard, Finished, Cancelled }

/// <summary>Other = to the destination of the passenger still in the car; Pickup = to this customer; Destination = on board.</summary>
public enum LegKind { Other, Pickup, Destination }

public record TrackPlace(string Address, double Lat, double Lng)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public GeoPoint Point => new(Lat, Lng);
}

public record TrackCar(string Plate, string? Make, string? Model, string? Color, string? Driver, double? Lat, double? Lng, short? Heading);

/// <param name="Line">[lat, lng] points.</param>
/// <param name="Routed">false = routing was down: a straight line without a time.</param>
public record TrackLeg(LegKind Kind, List<double[]> Line, int? Minutes, decimal? DistanceKm, bool Routed);

/// <param name="Language">The ride's chat / email language (page default when the link has none).</param>
/// <param name="Minutes">Time until the car reaches the customer (Coming) or the destination (OnBoard); null = unknown.</param>
public record TrackDto(long RideId, TrackStage Stage, string? Language, string? IssuerName, bool HasLogo,
    TrackPlace? Pickup, TrackPlace? Destination, TrackCar? Car, List<TrackLeg> Legs, int? Minutes, DateTime? ArriveAt,
    DateTime UpdatedAt);
