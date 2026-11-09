using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;

namespace TaxiDispatch.Api.Infrastructure;

[ApiController]
[Route("api/[controller]")]
public abstract class ApiControllerBase(TaxiDbContext db) : ControllerBase
{
    public const string UserHeader = "X-User-Id";

    protected TaxiDbContext Db { get; } = db;

    /// <summary>
    /// The user doing the change, used for created_by / updated_by.
    /// TEMPORARY: read from the X-User-Id header. Replace with the id from a real
    /// login (JWT/cookie claim) before going to production.
    /// Returns null when the header is missing or the user is unknown or disabled.
    /// </summary>
    protected async Task<int?> ActingUserIdAsync()
    {
        if (!int.TryParse(Request.Headers[UserHeader], out var id)) return null;
        var active = await Db.Users.AnyAsync(u => u.Id == id && u.DisabledAt == null);
        return active ? id : null;
    }

    protected ObjectResult NoActingUser() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized,
                title: $"Header {UserHeader} with an active user id is required");
}

public record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
