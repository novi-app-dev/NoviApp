using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;

namespace TaxiDispatch.Api.Services;

/// <summary>Issues the JWT returned by POST /api/auth/login.</summary>
public class TokenService(IOptions<JwtOptions> options)
{
    private readonly JwtOptions _jwt = options.Value;

    public (string Token, DateTime ExpiresAt) CreateToken(User user, string roleName)
    {
        var expiresAt = DateTime.UtcNow.AddMinutes(_jwt.AccessMinutes);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer,
            Audience = _jwt.Audience,
            Expires = expiresAt,
            SigningCredentials = new SigningCredentials(_jwt.SigningKey(), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [Claims.UserId] = user.Id.ToString(),
                [Claims.Username] = user.Username,
                [Claims.Role] = roleName,
                [Claims.Language] = user.Language
            }
        });
        return (token, expiresAt);
    }

    /// <summary>
    /// Driver app token (POST /api/driver/login): "sub" = driver id, role Driver, valid Jwt:DriverHours (a shift; the
    /// app logs in again after it). No refresh cookie: the app is not a browser.
    /// </summary>
    public (string Token, DateTime ExpiresAt) CreateDriverToken(Driver driver)
    {
        var expiresAt = DateTime.UtcNow.AddHours(_jwt.DriverHours);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer,
            Audience = _jwt.Audience,
            Expires = expiresAt,
            SigningCredentials = new SigningCredentials(_jwt.SigningKey(), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [Claims.UserId] = driver.Id.ToString(),
                [Claims.Username] = driver.Phone,
                [Claims.Role] = Roles.Driver
            }
        });
        return (token, expiresAt);
    }
}
