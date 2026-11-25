using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>Section "Jwt". The key comes from user-secrets / environment (Jwt__Key), never appsettings.</summary>
public class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "TaxiDispatch";
    public string Audience { get; set; } = "TaxiDispatch";
    public string Key { get; set; } = "";

    /// <summary>Access token (JWT) lifetime; the front end renews it silently with the refresh cookie.</summary>
    public int AccessMinutes { get; set; } = 15;

    /// <summary>Login ends after this long without a refresh (user's choice: 12 h idle).</summary>
    public int RefreshIdleHours { get; set; } = 12;

    /// <summary>Driver app token lifetime (one shift); the driver logs in again afterwards.</summary>
    public int DriverHours { get; set; } = 14;

    public SymmetricSecurityKey SigningKey() => new(Encoding.UTF8.GetBytes(Key));

    /// <summary>Fails startup with a clear message instead of an obscure error on the first login.</summary>
    public void Validate()
    {
        if (Encoding.UTF8.GetByteCount(Key) < 32)
            throw new InvalidOperationException(
                "Jwt:Key must be set and at least 32 bytes long (user-secrets or environment variable Jwt__Key).");
        if (AccessMinutes <= 0 || RefreshIdleHours <= 0 || DriverHours <= 0)
            throw new InvalidOperationException("Jwt:AccessMinutes, Jwt:RefreshIdleHours and Jwt:DriverHours must be positive.");
    }
}
