using System.Net.Http.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Test data with unique names / numbers, so tests sharing the database don't collide.</summary>
public static class Data
{
    private static int _seq = Random.Shared.Next(100000, 900000);

    public static int Next() => Interlocked.Increment(ref _seq);

    /// <summary>A Slovenian mobile number nobody else in the test run uses.</summary>
    public static string Phone() => $"041{Next():D6}";

    public static Task<IdDto> CompanyAsync(HttpClient admin, bool delayedPayment = true, string? name = null) =>
        admin.PostJsonAsync<IdDto>("/api/companies", new
        {
            name = name ?? $"Company {Next()}", companyType = "External", delayedPayment, discountPercent = 0,
        });

    public static Task<IdDto> DriverAsync(HttpClient admin, int? vehicleId = null) =>
        admin.PostJsonAsync<IdDto>("/api/drivers", new
        {
            name = "Test", surname = $"Driver{Next()}", driverNumber = $"D{Next()}", phone = Phone(), defaultVehicleId = vehicleId,
        });

    public static Task<IdDto> VehicleAsync(HttpClient admin) =>
        admin.PostJsonAsync<IdDto>("/api/vehicles", new
        {
            registration = $"LJ T{Next()}", vehicleNumber = $"V{Next()}", make = "Skoda", model = "Octavia", seats = 4,
        });

    public static Task<RideDto> RideAsync(HttpClient staff, int? companyId = null, string pickup = "Prešernov trg 1, Ljubljana",
        string? destination = null, string? note = null, int? paymentTypeId = null) =>
        staff.PostJsonAsync<RideDto>("/api/rides", new
        {
            source = "Phone", companyId, pickupAddress = pickup, pickupLat = 46.0514m, pickupLng = 14.5060m,
            destinationAddress = destination, destinationLat = destination is null ? (decimal?)null : 46.2237m,
            destinationLng = destination is null ? (decimal?)null : 14.4576m, note, paymentTypeId,
        });

    /// <summary>Ordered → assigned → picked up → completed with this final price.</summary>
    public static async Task CompleteAsync(HttpClient staff, long rideId, int driverId, int vehicleId, decimal price)
    {
        await staff.PostAsJsonAsync($"/api/rides/{rideId}/assign", new { driverId, vehicleId }).Ok();
        await staff.PostAsync($"/api/rides/{rideId}/pickup", null).Ok();
        await staff.PostAsJsonAsync($"/api/rides/{rideId}/complete", new { finalPrice = price }).Ok();
    }
}

public record RideDto(long Id, string Status, int? CompanyId, string PickupAddress, string? DestinationAddress, decimal? FinalPrice);
public record Paged<T>(List<T> Items, int Total, int Page, int PageSize);
