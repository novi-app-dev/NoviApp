using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Login sessions behind the 15-minute access token (see <see cref="RefreshToken"/>). The raw token only ever lives in
/// the browser's HttpOnly cookie <see cref="CookieName"/>; the database keeps its SHA-256.
/// </summary>
public class RefreshTokens(TaxiDbContext db, IOptions<JwtOptions> options)
{
    public const string CookieName = "taxi_refresh";
    public const string CookiePath = "/api/auth";

    /// <summary>
    /// A replaced token still works this long: the call center and the map window may refresh at the same moment
    /// with the same cookie. Later reuse = a stolen copy → the whole login ends.
    /// </summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    private readonly JwtOptions _jwt = options.Value;

    /// <summary>A new token: a new login (no family) or the replacement of one in that family.</summary>
    public async Task<(string Token, DateTime ExpiresAt)> IssueAsync(int userId, Guid? familyId = null, CancellationToken ct = default)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTime.UtcNow;
        var row = new RefreshToken
        {
            UserId = userId,
            FamilyId = familyId ?? Guid.NewGuid(),
            TokenHash = Hash(raw),
            CreatedAt = now,
            ExpiresAt = now.AddHours(_jwt.RefreshIdleHours)
        };
        db.RefreshTokens.Add(row);
        await db.SaveChangesAsync(ct);
        return (raw, row.ExpiresAt);
    }

    /// <summary>Replaces a valid token with a new one; null when it is unknown, expired, revoked or reused too late.</summary>
    public async Task<(int UserId, Guid FamilyId, string Token, DateTime ExpiresAt)?> RotateAsync(string raw, CancellationToken ct = default)
    {
        var hash = Hash(raw);
        var row = await db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        var now = DateTime.UtcNow;
        if (row is null || row.RevokedAt is not null || row.ExpiresAt <= now) return null;

        if (row.ReplacedAt is null)
        {
            // only one of two simultaneous refreshes marks it; the other one is inside the grace period anyway
            await db.RefreshTokens.Where(t => t.Id == row.Id && t.ReplacedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ReplacedAt, now), ct);
        }
        else if (now - row.ReplacedAt.Value > Grace)
        {
            await RevokeFamilyAsync(row.FamilyId, ct);
            return null;
        }

        var (token, expiresAt) = await IssueAsync(row.UserId, row.FamilyId, ct);
        return (row.UserId, row.FamilyId, token, expiresAt);
    }

    /// <summary>Logout: ends the login the token belongs to.</summary>
    public async Task RevokeAsync(string raw, CancellationToken ct = default)
    {
        var hash = Hash(raw);
        var family = await db.RefreshTokens.Where(t => t.TokenHash == hash).Select(t => (Guid?)t.FamilyId).FirstOrDefaultAsync(ct);
        if (family is { } f) await RevokeFamilyAsync(f, ct);
    }

    public Task RevokeFamilyAsync(Guid familyId, CancellationToken ct = default) =>
        db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct);

    /// <summary>Every login of the user (disabled, or an admin set a new password).</summary>
    public Task RevokeUserAsync(int userId, CancellationToken ct = default) =>
        db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct);

    /// <summary>Housekeeping (called on login): rows expired for more than a day are of no use.</summary>
    public Task DeleteExpiredAsync(CancellationToken ct = default)
    {
        var before = DateTime.UtcNow.AddDays(-1);
        return db.RefreshTokens.Where(t => t.ExpiresAt < before).ExecuteDeleteAsync(ct);
    }

    public static void SetCookie(HttpContext http, string token, DateTime expiresAt) =>
        http.Response.Cookies.Append(CookieName, token, Options(http, expiresAt));

    public static void ClearCookie(HttpContext http) =>
        http.Response.Cookies.Delete(CookieName, Options(http, null));

    public static string? FromCookie(HttpContext http) =>
        http.Request.Cookies.TryGetValue(CookieName, out var v) && !string.IsNullOrEmpty(v) ? v : null;

    private static CookieOptions Options(HttpContext http, DateTime? expiresAt) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        // HTTPS-only deployments always mark it Secure (Https:Required, see Infrastructure/HttpsOnly.cs)
        Secure = http.Request.IsHttps
            || http.RequestServices.GetService<IOptions<HttpsOptions>>()?.Value.Required == true,
        Path = CookiePath,
        Expires = expiresAt is { } e ? new DateTimeOffset(e, TimeSpan.Zero) : null,
        IsEssential = true
    };

    private static string Hash(string raw) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}
