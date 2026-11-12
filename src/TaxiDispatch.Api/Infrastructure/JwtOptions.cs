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
    public int LifetimeHours { get; set; } = 12;

    public SymmetricSecurityKey SigningKey() => new(Encoding.UTF8.GetBytes(Key));

    /// <summary>Fails startup with a clear message instead of an obscure error on the first login.</summary>
    public void Validate()
    {
        if (Encoding.UTF8.GetByteCount(Key) < 32)
            throw new InvalidOperationException(
                "Jwt:Key must be set and at least 32 bytes long (user-secrets or environment variable Jwt__Key).");
        if (LifetimeHours <= 0)
            throw new InvalidOperationException("Jwt:LifetimeHours must be positive.");
    }
}
