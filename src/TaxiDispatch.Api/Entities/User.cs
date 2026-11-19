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

    public int RoleId { get; set; }
    public Role Role { get; set; } = null!;

    /// <summary>NULL only for the first administrator.</summary>
    public int? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Both NULL = active user.</summary>
    public int? DisabledById { get; set; }
    public DateTime? DisabledAt { get; set; }
}
