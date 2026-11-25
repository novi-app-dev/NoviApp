using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TaxiDispatch.Api.Infrastructure;

/// <summary>
/// Tells PostgreSQL who is working: every time EF opens a connection it sets the session setting "taxi.user_id" to the
/// logged-in user (JWT "sub"), or to '' for the phone system / background jobs. The audit triggers (audit_row(), see the
/// AddAuditTables migration) store it as changed_by_id. Set on every open, so a pooled connection never keeps an
/// earlier request's user.
/// </summary>
public sealed class AuditUserInterceptor(IHttpContextAccessor http) : DbConnectionInterceptor
{
    public const string Setting = "taxi.user_id";

    // a driver token's "sub" is a driver id, not a user: driver app changes count as "System"
    private string UserId =>
        http.HttpContext?.User.FindFirst(Claims.Role)?.Value != Roles.Driver
        && int.TryParse(http.HttpContext?.User.FindFirst(Claims.UserId)?.Value, out var id) ? id.ToString() : "";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var cmd = Command(connection);
        cmd.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var cmd = Command(connection);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand Command(DbConnection connection)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT set_config('{Setting}', @user, false)";
        var p = cmd.CreateParameter();
        p.ParameterName = "user";
        p.Value = UserId;
        cmd.Parameters.Add(p);
        return cmd;
    }
}
