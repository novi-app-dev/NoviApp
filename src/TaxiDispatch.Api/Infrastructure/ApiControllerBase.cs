using Microsoft.AspNetCore.Mvc;
using TaxiDispatch.Api.Data;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>
/// Base for all API controllers. Access rules are [Authorize(Policy = ...)] attributes (see <see cref="Policies"/>);
/// without one, an endpoint needs a logged-in staff member.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public abstract class ApiControllerBase(TaxiDbContext db) : ControllerBase
{
    protected TaxiDbContext Db { get; } = db;

    /// <summary>
    /// Id of the logged-in user (JWT "sub" claim), used for created_by / updated_by / answered_by.
    /// Null when not logged in or when the caller is the phone system (API key).
    /// Disabled users never get here: their token is rejected in the JWT OnTokenValidated event.
    /// </summary>
    protected int? ActingUserId =>
        int.TryParse(User.FindFirst(Claims.UserId)?.Value, out var id) ? id : null;

    protected Task<int?> ActingUserIdAsync() => Task.FromResult(ActingUserId);

    protected ObjectResult NoActingUser() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Log in as an active user (Authorization: Bearer <token>)");
}

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
