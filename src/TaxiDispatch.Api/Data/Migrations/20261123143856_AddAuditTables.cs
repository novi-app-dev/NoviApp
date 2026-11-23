using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Shadow (audit) tables for drivers, vehicles, rides and the driver / vehicle documents (user's choice). Every insert,
    /// update and delete stores the whole row as jsonb with who (session setting taxi.user_id, set by
    /// AuditUserInterceptor) and when. Written by the trigger function audit_row(), so every change is caught, whatever
    /// code makes it. Rides only log insert / update: rides are only deleted when archived to taxi_history.
    /// Hidden columns (driver photo, PIN hash) are left out of the copy; only that they changed is kept (changed_fields).
    /// An update that changes nothing is not logged.
    /// </summary>
    public partial class AddAuditTables : Migration
    {
        /// <summary>Audited table, the column of its owner (for documents) and the hidden columns.</summary>
        private static readonly (string Table, string Owner, string[] Hidden, string Events)[] Audited =
        [
            ("drivers", "", ["photo", "password_hash"], "INSERT OR UPDATE OR DELETE"),
            ("vehicles", "", [], "INSERT OR UPDATE OR DELETE"),
            ("rides", "", [], "INSERT OR UPDATE"),
            ("driver_documents", "driver_id", [], "INSERT OR UPDATE OR DELETE"),
            ("vehicle_documents", "vehicle_id", [], "INSERT OR UPDATE OR DELETE"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- TG_ARGV[0] = owner column ('' = none), TG_ARGV[1..] = hidden columns
                CREATE FUNCTION audit_row() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    old_j jsonb := CASE WHEN TG_OP <> 'INSERT' THEN to_jsonb(OLD) END;
                    new_j jsonb := CASE WHEN TG_OP <> 'DELETE' THEN to_jsonb(NEW) END;
                    row_j jsonb;
                    fields text[] := '{}';
                    hidden text[] := TG_ARGV[1:];
                    owner text := TG_ARGV[0];
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        SELECT coalesce(array_agg(n.key ORDER BY n.key), '{}') INTO fields
                        FROM jsonb_each(new_j) n WHERE old_j -> n.key IS DISTINCT FROM n.value;
                        IF cardinality(fields) = 0 THEN RETURN NULL; END IF;
                    END IF;
                    row_j := coalesce(new_j, old_j) - hidden;
                    EXECUTE format('INSERT INTO %I (record_id, owner_id, operation, changed_by_id, changed_fields, data)
                                    VALUES ($1, $2, $3, $4, $5, $6)', TG_TABLE_NAME || '_audit')
                    USING (row_j ->> 'id')::bigint,
                          CASE WHEN owner <> '' THEN (row_j ->> owner)::bigint END,
                          lower(TG_OP),
                          nullif(current_setting('taxi.user_id', true), '')::integer,
                          fields,
                          row_j;
                    RETURN NULL;
                END $$;
                """);

            foreach (var (table, owner, hidden, events) in Audited)
            {
                var args = string.Join(", ", new[] { owner }.Concat(hidden).Select(a => $"'{a}'"));
                migrationBuilder.Sql($"""
                    CREATE TABLE {table}_audit (
                        id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                        record_id bigint NOT NULL,
                        owner_id bigint,
                        operation varchar(6) NOT NULL CHECK (operation IN ('insert', 'update', 'delete')),
                        changed_at timestamptz NOT NULL DEFAULT now(),
                        changed_by_id integer REFERENCES users (id) ON DELETE SET NULL,
                        changed_fields text[] NOT NULL DEFAULT ARRAY[]::text[],
                        data jsonb NOT NULL
                    );
                    CREATE INDEX ix_{table}_audit_record ON {table}_audit (record_id, id);
                    {(owner != "" ? $"CREATE INDEX ix_{table}_audit_owner ON {table}_audit (owner_id, id);" : "")}
                    CREATE TRIGGER trg_{table}_audit AFTER {events} ON {table}
                        FOR EACH ROW EXECUTE FUNCTION audit_row({args});
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, _, _, _) in Audited)
                migrationBuilder.Sql($"DROP TRIGGER trg_{table}_audit ON {table}; DROP TABLE {table}_audit;");
            migrationBuilder.Sql("DROP FUNCTION audit_row();");
        }
    }
}
