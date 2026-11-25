using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;

namespace TaxiDispatch.Api.Services;

/// <param name="Field">Column name (snake_case), as in the database.</param>
/// <param name="Old">Value before (raw JSON value; null = empty); null for a new record.</param>
/// <param name="Hidden">A hidden column (driver photo / PIN): only that it changed is known.</param>
public record AuditChange(string Field, JsonElement? Old, JsonElement? New, bool Hidden = false);

/// <param name="Kind">"driver", "vehicle", "ride", "driver_document", "vehicle_document", "company", "tariff" or "user".</param>
/// <param name="Operation">"insert", "update" or "delete".</param>
/// <param name="Summary">For documents: type, number and valid until of the document the line is about.</param>
public record AuditEntryDto(long Id, string Kind, long RecordId, string Operation, DateTime ChangedAt,
    int? ChangedById, string? ChangedBy, List<AuditChange> Changes, Dictionary<string, JsonElement>? Summary);

/// <summary>
/// Reads the shadow tables written by the audit_row() trigger (migration AddAuditTables) and turns each version into
/// "field: old → new" by comparing it with the previous version of the same record.
/// </summary>
public class AuditLog(TaxiDbContext db)
{
    public const int Limit = 500;

    /// <summary>Bookkeeping columns that change with every edit and say nothing new.</summary>
    private static readonly HashSet<string> Noise = ["updated_at", "updated_by_id", "created_at", "created_by_id"];

    private static readonly string[] DocumentSummary = ["document_type", "document_number", "valid_until"];

    /// <summary>Shadow tables per screen: (table, kind, column the id is matched against).</summary>
    private static readonly Dictionary<string, (string Table, string Kind, string Column)[]> Sources = new()
    {
        ["drivers"] = [("drivers_audit", "driver", "record_id"), ("driver_documents_audit", "driver_document", "owner_id")],
        ["vehicles"] = [("vehicles_audit", "vehicle", "record_id"), ("vehicle_documents_audit", "vehicle_document", "owner_id")],
        ["rides"] = [("rides_audit", "ride", "record_id")],
        ["companies"] = [("companies_audit", "company", "record_id")],
        ["tariffs"] = [("tariffs_audit", "tariff", "record_id")],
        ["users"] = [("users_audit", "user", "record_id")],
    };

    public static bool Knows(string entity) => Sources.ContainsKey(entity);

    /// <summary>Newest first, at most <see cref="Limit"/> lines.</summary>
    public async Task<List<AuditEntryDto>> ForAsync(string entity, long id, CancellationToken ct = default)
    {
        var result = new List<AuditEntryDto>();
        var conn = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            foreach (var (table, kind, column) in Sources[entity])
            {
                await using var cmd = conn.CreateCommand();
                // table and column come from the fixed list above, never from the request
                cmd.CommandText = $"""
                    SELECT a.id, a.record_id, a.operation, a.changed_at, a.changed_by_id, u.full_name, a.changed_fields, a.data::text
                    FROM {table} a LEFT JOIN users u ON u.id = a.changed_by_id
                    WHERE a.{column} = @id
                    ORDER BY a.id
                    """;
                var p = cmd.CreateParameter();
                p.ParameterName = "id";
                p.Value = id;
                cmd.Parameters.Add(p);

                var previous = new Dictionary<long, JsonElement>();
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var recordId = reader.GetInt64(1);
                    var operation = reader.GetString(2);
                    var fields = reader.GetFieldValue<string[]>(6);
                    var data = JsonDocument.Parse(reader.GetString(7)).RootElement.Clone();
                    previous.TryGetValue(recordId, out var before);
                    var hasBefore = previous.ContainsKey(recordId);
                    previous[recordId] = data;

                    var changes = operation != "update" ? [] : fields.Where(f => !Noise.Contains(f)).Select(f =>
                    {
                        var hidden = !data.TryGetProperty(f, out var now);
                        return new AuditChange(f,
                            hidden || !hasBefore || !before.TryGetProperty(f, out var was) ? null : was,
                            hidden ? null : now, hidden);
                    }).ToList();
                    if (operation == "update" && changes.Count == 0) continue; // only bookkeeping columns changed

                    var summary = kind.EndsWith("_document")
                        ? DocumentSummary.Where(k => data.TryGetProperty(k, out _)).ToDictionary(k => k, k => data.GetProperty(k))
                        : null;
                    result.Add(new AuditEntryDto(reader.GetInt64(0), kind, recordId, operation,
                        reader.GetFieldValue<DateTime>(3), reader.IsDBNull(4) ? null : reader.GetInt32(4),
                        reader.IsDBNull(5) ? null : reader.GetString(5), changes, summary));
                }
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
        return result.OrderByDescending(e => e.ChangedAt).ThenByDescending(e => e.Id).Take(Limit).ToList();
    }
}
