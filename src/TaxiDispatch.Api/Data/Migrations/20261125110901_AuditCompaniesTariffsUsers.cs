using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Shadow tables for companies, tariffs and users (user's choice), written by the same audit_row() trigger as
    /// AddAuditTables. audit_row() learns "ignored" columns (argument prefixed with '!'): left out of the copy AND not
    /// counted as a change, so the login lockout counters (users.failed_logins / locked_until) don't log a line per
    /// wrong password. The user's password hash is hidden (only that it changed is kept).
    /// </summary>
    public partial class AuditCompaniesTariffsUsers : Migration
    {
        private static readonly (string Table, string[] Args)[] Audited =
        [
            ("companies", []),
            ("tariffs", []),
            ("users", ["password_hash", "!failed_logins", "!locked_until"]),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- TG_ARGV[0] = owner column ('' = none), TG_ARGV[1..] = hidden columns ('!name' = ignored completely)
                CREATE OR REPLACE FUNCTION audit_row() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    old_j jsonb := CASE WHEN TG_OP <> 'INSERT' THEN to_jsonb(OLD) END;
                    new_j jsonb := CASE WHEN TG_OP <> 'DELETE' THEN to_jsonb(NEW) END;
                    row_j jsonb;
                    fields text[] := '{}';
                    hidden text[];
                    ignored text[];
                    owner text := TG_ARGV[0];
                BEGIN
                    SELECT coalesce(array_agg(a) FILTER (WHERE left(a, 1) <> '!'), '{}'),
                           coalesce(array_agg(substr(a, 2)) FILTER (WHERE left(a, 1) = '!'), '{}')
                    INTO hidden, ignored
                    FROM unnest(TG_ARGV[1:]) a;
                    IF TG_OP = 'UPDATE' THEN
                        SELECT coalesce(array_agg(n.key ORDER BY n.key), '{}') INTO fields
                        FROM jsonb_each(new_j) n
                        WHERE old_j -> n.key IS DISTINCT FROM n.value AND NOT n.key = ANY (ignored);
                        IF cardinality(fields) = 0 THEN RETURN NULL; END IF;
                    END IF;
                    row_j := coalesce(new_j, old_j) - hidden - ignored;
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

            foreach (var (table, args) in Audited)
            {
                var argList = string.Join(", ", new[] { "" }.Concat(args).Select(a => $"'{a}'"));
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
                    CREATE TRIGGER trg_{table}_audit AFTER INSERT OR UPDATE OR DELETE ON {table}
                        FOR EACH ROW EXECUTE FUNCTION audit_row({argList});
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, _) in Audited)
                migrationBuilder.Sql($"DROP TRIGGER trg_{table}_audit ON {table}; DROP TABLE {table}_audit;");
            // the older triggers pass no '!' arguments, so the extended audit_row() behaves as before for them
        }
    }
}
