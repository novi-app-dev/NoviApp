namespace TaxiDispatch.Api.Infrastructure;

/// <summary>Role names as seeded in the roles table, and the claim types used in the JWT.</summary>
public static class Roles
{
    public const string Administrator = "Administrator";
    public const string Supervisor = "Supervisor";
    public const string Dispatcher = "Dispatcher";

    /// <summary>Not a database role: the phone system authenticated with the API key.</summary>
    public const string PhoneSystem = "PhoneSystem";

    public static readonly string[] Staff = [Administrator, Supervisor, Dispatcher];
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

    /// <summary>Administrator or Supervisor.</summary>
    public const string Supervisor = "Supervisor";

    /// <summary>Administrator only.</summary>
    public const string Admin = "Admin";

    /// <summary>The phone system (X-Api-Key) or any logged-in user.</summary>
    public const string PhoneSystem = "PhoneSystem";

    /// <summary>Only the phone system (X-Api-Key): it alone knows which extension rang or picked up.</summary>
    public const string PhoneSystemOnly = "PhoneSystemOnly";
}
