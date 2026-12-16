using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Entities;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = null!;
    public string FullName { get; set; } = null!;

    /// <summary>Hash produced by PasswordHasher, never the plain password.</summary>
    public string PasswordHash { get; set; } = null!;

    /// <summary>Phone extension (PBX) of this dispatcher; incoming calls ringing there pop up on their screen. Unique, optional.</summary>
    public string? Extension { get; set; }

    /// <summary>Screen language: en (default), sl, de, sr (Serbian, Latin). Also the language of the API's error messages.</summary>
    public string Language { get; set; } = Languages.Default;

    /// <summary>Colour theme the user picked (<see cref="Themes"/>); NULL = the installation's default (admin).</summary>
    public string? Theme { get; set; }

    public int RoleId { get; set; }
    public Role Role { get; set; } = null!;

    /// <summary>Partner users only (Internal partner = their Internal company, External partner = their External company).</summary>
    public int? CompanyId { get; set; }
    public Company? Company { get; set; }

    /// <summary>Internal partner only: may also see the rides driven by the company's drivers (admin's choice).</summary>
    public bool PartnerCanSeeRides { get; set; }

    /// <summary>NULL only for the first administrator.</summary>
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Wrong passwords in a row since the last good login / lock (<see cref="LoginLockout"/>).</summary>
    public int FailedLogins { get; set; }

    /// <summary>Set after <see cref="LoginLockout.MaxFailures"/> wrong passwords: no login until then (an admin can unlock).</summary>
    public DateTime? LockedUntil { get; set; }

    /// <summary>Both NULL = active user.</summary>
    public int? DisabledById { get; set; }
    public DateTime? DisabledAt { get; set; }
}

/// <summary>Login lockout (user's choice): 5 wrong passwords in a row lock the account for 15 minutes.</summary>
public static class LoginLockout
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(15);
}
