namespace TaxiDispatch.Api.Infrastructure;

/// <summary>Role names as seeded in the roles table, and the claim types used in the JWT.</summary>
public static class Roles
{
    public const string Administrator = "Administrator";
    public const string Supervisor = "Supervisor";
    public const string Dispatcher = "Dispatcher";

    /// <summary>Not a database role: the phone system authenticated with the API key.</summary>
    public const string PhoneSystem = "PhoneSystem";

    /// <summary>Driver firm: its own cars, drivers, vehicles (and their rides when the user may see them).</summary>
    public const string InternalPartner = "Internal partner";

    /// <summary>Customer company (hotel...): orders and sees its own rides.</summary>
    public const string ExternalPartner = "External partner";

    /// <summary>
    /// Not a database role: a driver logged in with phone + PIN (POST /api/driver/login). "sub" is then the DRIVER id,
    /// so driver tokens only work on the driver API (/api/driver/*) and the driver hub.
    /// </summary>
    public const string Driver = "Driver";

    public static readonly string[] Staff = [Administrator, Supervisor, Dispatcher];
    public static readonly string[] Partners = [InternalPartner, ExternalPartner];
    public static readonly string[] Everyone = [.. Staff, .. Partners];

    /// <summary>Partner roles need a company of this type.</summary>
    public static Entities.CompanyType? PartnerCompanyType(string role) => role switch
    {
        InternalPartner => Entities.CompanyType.Internal,
        ExternalPartner => Entities.CompanyType.External,
        _ => null
    };
}

public static class Claims
{
    public const string UserId = "sub";
    public const string Username = "unique_name";
    public const string Role = "role";
    public const string Language = "lang";
}

/// <summary>
/// Authorization policy names. Everything without an attribute needs a logged-in staff member (fallback policy).
/// </summary>
public static class Policies
{
    /// <summary>Any logged-in user (Administrator, Supervisor, Dispatcher).</summary>
    public const string Staff = "Staff";

    /// <summary>Any logged-in user, partners included (own account: me, password, language).</summary>
    public const string AnyUser = "AnyUser";

    /// <summary>Internal or External partner (the partner portal's API, always filtered by the user's company).</summary>
    public const string Partner = "Partner";
    public const string InternalPartner = "InternalPartner";
    public const string ExternalPartner = "ExternalPartner";

    /// <summary>A driver (driver app): only the driver API, always for the driver in the token.</summary>
    public const string Driver = "Driver";

    /// <summary>Administrator or Supervisor.</summary>
    public const string Supervisor = "Supervisor";

    /// <summary>Administrator only.</summary>
    public const string Admin = "Admin";

    /// <summary>The phone system (X-Api-Key) or any logged-in user.</summary>
    public const string PhoneSystem = "PhoneSystem";

    /// <summary>Only the phone system (X-Api-Key): it alone knows which extension rang or picked up.</summary>
    public const string PhoneSystemOnly = "PhoneSystemOnly";
}
