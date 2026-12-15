using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>
/// Turns database constraint violations (duplicate phone, record still in use,
/// failed check constraint) into 409 Conflict instead of 500.
/// </summary>
public class DbConflictExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception ex, CancellationToken ct)
    {
        if (ex is DbUpdateConcurrencyException)
        {
            http.Response.StatusCode = StatusCodes.Status409Conflict;
            return await problems.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = http,
                ProblemDetails = new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Changed by someone else",
                    Detail = "The record was changed by another user in the meantime. Reload it and try again."
                }
            });
        }

        // SaveChanges wraps it in DbUpdateException; ExecuteUpdate/ExecuteDelete throw it directly
        var pg = ex as PostgresException ?? (ex as DbUpdateException)?.InnerException as PostgresException;
        if (pg is null) return false;

        var title = pg.SqlState switch
        {
            PostgresErrorCodes.UniqueViolation => DuplicateField(pg.ConstraintName) is { } field
                ? $"This {field} is already used by another record" : "Duplicate value",
            PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation
                => "Referenced record is missing or still in use",
            PostgresErrorCodes.CheckViolation => "Value violates a rule",
            _ => null
        };
        if (title is null) return false;

        http.Response.StatusCode = StatusCodes.Status409Conflict;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = title,
                Detail = pg.ConstraintName is null ? pg.MessageText : $"{pg.MessageText} ({pg.ConstraintName})"
            }
        });
    }

    /// <summary>Column of a unique index (ix_drivers_driver_number, uq_…) → the field name in the message; null = unknown.</summary>
    private static readonly (string Column, string Field)[] Fields =
    [
        ("driver_number", "driver number"), ("vehicle_number", "car number"), ("phone_number", "phone number"),
        ("phone", "phone number"), ("email", "email"), ("registration", "registration"), ("vin", "VIN"),
        ("extension", "extension"), ("username", "user name"), ("user_name", "user name"), ("tax_id", "tax number"),
    ];

    public static string? DuplicateField(string? constraint) =>
        constraint is null ? null : Fields.FirstOrDefault(f => constraint.EndsWith("_" + f.Column, StringComparison.Ordinal)).Field;
}
