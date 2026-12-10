using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services;

/// <param name="Field">Column name (snake_case), as in the database.</param>
/// <param name="Old">Value before (raw JSON value; null = empty); null for a new record.</param>
/// <param name="Hidden">A hidden column (driver photo / PIN): only that it changed is known.</param>
public record AuditChange(string Field, JsonElement? Old, JsonElement? New, bool Hidden = false);

/// <param name="Kind">"driver", "vehicle", "ride", "driver_document", "vehicle_document", "company", "company_category"
/// (special request added = insert / removed = delete), "tariff", "user", "payment_type", "setting" (app_settings, key in
/// Summary) or "invoice_settings".</param>
/// <param name="Operation">"insert", "update" or "delete".</param>
/// <param name="Summary">For documents: type, number and valid until of the document the line is about; for special
/// requests: category and category_type; for settings: key.</param>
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
    private static readonly string[] CategorySummary = ["category", "category_type"];

    /// <summary>Shadow tables per screen: (table, kind, column the id is matched against, data keys copied to Summary).</summary>
    private static readonly Dictionary<string, (string Table, string Kind, string Column, string[]? Summary)[]> Sources = new()
    {
        ["drivers"] = [("drivers_audit", "driver", "record_id", null), ("driver_documents_audit", "driver_document", "owner_id", DocumentSummary)],
        ["vehicles"] = [("vehicles_audit", "vehicle", "record_id", null), ("vehicle_documents_audit", "vehicle_document", "owner_id", DocumentSummary)],
        ["rides"] = [("rides_audit", "ride", "record_id", null)],
        ["companies"] = [("companies_audit", "company", "record_id", null), ("company_categories_audit", "company_category", "record_id", CategorySummary)],
        ["tariffs"] = [("tariffs_audit", "tariff", "record_id", null)],
        ["users"] = [("users_audit", "user", "record_id", null)],
        ["paymenttypes"] = [("payment_types_audit", "payment_type", "record_id", null)],
    };

    public static bool Knows(string entity) => Sources.ContainsKey(entity);

    /// <summary>
    /// System settings history, newest first, at most <see cref="Limit"/> lines: app_settings (one line per changed key,
    /// old → new value; delete = back to the built-in value), the invoice settings row and the mail server row.
    /// </summary>
    public async Task<List<AuditEntryDto>> SettingsAsync(CancellationToken ct = default)
    {
        var result = await ForAsync([("invoice_settings_audit", "invoice_settings", "record_id", null)], InvoiceSettings.SingletonId, ct);
        result.AddRange(await ForAsync([("mail_settings_audit", "mail_settings", "record_id", null)], MailSettings.SingletonId, ct));
        var conn = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT a.id, a.key, a.operation, a.changed_at, a.changed_by_id, u.full_name, a.old_value, a.new_value
                FROM app_settings_audit a LEFT JOIN users u ON u.id = a.changed_by_id
                ORDER BY a.id DESC
                LIMIT {Limit}
                """;
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var key = reader.GetString(1);
                JsonElement? Value(int i) => reader.IsDBNull(i) ? null : JsonSerializer.SerializeToElement(reader.GetString(i));
                result.Add(new AuditEntryDto(reader.GetInt64(0), "setting", 0, reader.GetString(2),
                    reader.GetFieldValue<DateTime>(3), reader.IsDBNull(4) ? null : reader.GetInt32(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5), [new AuditChange(key, Value(6), Value(7))],
                    new() { ["key"] = JsonSerializer.SerializeToElement(key) }));
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
        return result.OrderByDescending(e => e.ChangedAt).ThenByDescending(e => e.Id).Take(Limit).ToList();
    }

    /// <summary>Newest first, at most <see cref="Limit"/> lines.</summary>
    public Task<List<AuditEntryDto>> ForAsync(string entity, long id, CancellationToken ct = default) =>
        ForAsync(Sources[entity], id, ct);

    private async Task<List<AuditEntryDto>> ForAsync((string Table, string Kind, string Column, string[]? Summary)[] sources,
        long id, CancellationToken ct)
    {
        var result = new List<AuditEntryDto>();
        var conn = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            foreach (var (table, kind, column, summaryKeys) in sources)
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

                    var summary = summaryKeys is not null
                        ? summaryKeys.Where(k => data.TryGetProperty(k, out _)).ToDictionary(k => k, k => data.GetProperty(k))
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
