namespace TaxiDispatch.Api.Entities;

/// <summary>
/// Login session behind the short access token (user's choice: 15-minute access token, logged out after 12 hours
/// without use). The browser keeps the token in an HttpOnly cookie; only its SHA-256 hash is stored. Every refresh
/// replaces the token with a new one of the same family (rotation); reusing a replaced token after the grace period
/// ends the whole family (stolen token). Logout ends the family; disabling a user or an admin password reset ends all.
/// </summary>
public class RefreshToken
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>All tokens of one login (the first one and its replacements).</summary>
    public Guid FamilyId { get; set; }

    /// <summary>SHA-256 of the token, hex (64 characters).</summary>
    public string TokenHash { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    /// <summary>Idle limit: created_at + 12 h (each refresh makes a new token, so using the app keeps the login alive).</summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>When a refresh replaced this token.</summary>
    public DateTime? ReplacedAt { get; set; }

    /// <summary>Logout, reuse, disable or password reset.</summary>
    public DateTime? RevokedAt { get; set; }
}
