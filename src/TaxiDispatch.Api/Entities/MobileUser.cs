namespace TaxiDispatch.Api.Entities;

/// <summary>
/// A customer who orders through the mobile app (user's columns: the basic set). The phone is the login; it is also
/// linked to the phone_numbers row of the same number, so the call center sees app users and callers as one customer.
/// Optionally belongs to an existing client. Deactivated, never deleted. The app's own API (sign-up, login) comes later.
/// </summary>
public class MobileUser
{
    public int Id { get; set; }

    /// <summary>E.164, unique: the login.</summary>
    public string Phone { get; set; } = null!;

    public string Name { get; set; } = null!;
    public string Surname { get; set; } = null!;

    /// <summary>Unique when set.</summary>
    public string? Email { get; set; }

    /// <summary>ASP.NET PasswordHasher (v3) hash; never sent out (DTO: hasPassword).</summary>
    public string? PasswordHash { get; set; }

    /// <summary>When the phone was confirmed (SMS code in the app); NULL = not confirmed yet.</summary>
    public DateTime? PhoneVerifiedAt { get; set; }

    public bool Blocked { get; set; }
    public bool Active { get; set; } = true;
    public DateTime? LastLoginAt { get; set; }

    /// <summary>The phone_numbers row of <see cref="Phone"/> (created when missing).</summary>
    public int? PhoneNumberId { get; set; }
    public PhoneNumber? PhoneNumber { get; set; }

    /// <summary>Existing client the app user belongs to (e.g. a company employee); optional.</summary>
    public int? ClientId { get; set; }
    public Client? Client { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public List<MobileUserAddress> Addresses { get; set; } = [];
}

/// <summary>A saved (favourite) address of an app user: "Home", "Work"...</summary>
public class MobileUserAddress
{
    public int Id { get; set; }
    public int MobileUserId { get; set; }
    public MobileUser MobileUser { get; set; } = null!;

    public string Label { get; set; } = null!;
    public string Address { get; set; } = null!;
    public decimal? Lat { get; set; }
    public decimal? Lng { get; set; }
    public DateTime CreatedAt { get; set; }
}
