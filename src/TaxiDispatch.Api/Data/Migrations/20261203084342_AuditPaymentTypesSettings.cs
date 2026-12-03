using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxiDispatch.Api.Data.Migrations
{
    /// <summary>
    /// Change history for the last pieces (open item 7): payment types and invoice settings use the generic audit_row()
    /// trigger (invoice logo hidden: only that it changed is kept). company_categories (a company's special requests) has
    /// no id column, so its own trigger writes company_categories_audit with record_id = company_id, owner_id =
    /// category_id and the category's name + type frozen in data (insert = request added, delete = removed). app_settings
    /// is keyed by text, so app_settings_audit keeps the key with the old and new value (no line when the value stays).
    /// </summary>
    public partial class AuditPaymentTypesSettings : Migration
    {
        private const string Columns = """
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            record_id bigint NOT NULL,
            owner_id bigint,
            operation varchar(6) NOT NULL CHECK (operation IN ('insert', 'update', 'delete')),
            changed_at timestamptz NOT NULL DEFAULT now(),
            changed_by_id integer REFERENCES users (id) ON DELETE SET NULL,
            changed_fields text[] NOT NULL DEFAULT ARRAY[]::text[],
            data jsonb NOT NULL
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                CREATE TABLE payment_types_audit ({Columns});
                CREATE INDEX ix_payment_types_audit_record ON payment_types_audit (record_id, id);
                CREATE TRIGGER trg_payment_types_audit AFTER INSERT OR UPDATE OR DELETE ON payment_types
                    FOR EACH ROW EXECUTE FUNCTION audit_row('');

                CREATE TABLE invoice_settings_audit ({Columns});
                CREATE INDEX ix_invoice_settings_audit_record ON invoice_settings_audit (record_id, id);
                CREATE TRIGGER trg_invoice_settings_audit AFTER INSERT OR UPDATE OR DELETE ON invoice_settings
                    FOR EACH ROW EXECUTE FUNCTION audit_row('', 'logo');

                CREATE TABLE company_categories_audit ({Columns});
                CREATE INDEX ix_company_categories_audit_record ON company_categories_audit (record_id, id);
                CREATE FUNCTION audit_company_category() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    r company_categories := CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
                BEGIN
                    INSERT INTO company_categories_audit (record_id, owner_id, operation, changed_by_id, data)
                    SELECT r.company_id, r.category_id, lower(TG_OP),
                           nullif(current_setting('taxi.user_id', true), '')::integer,
                           jsonb_build_object('company_id', r.company_id, 'category_id', r.category_id,
                                              'category', c.name, 'category_type', ct.type)
                    FROM (SELECT 1) one
                    LEFT JOIN categories c ON c.id = r.category_id
                    LEFT JOIN category_types ct ON ct.id = c.type_id;
                    RETURN NULL;
                END $$;
                CREATE TRIGGER trg_company_categories_audit AFTER INSERT OR DELETE ON company_categories
                    FOR EACH ROW EXECUTE FUNCTION audit_company_category();

                CREATE TABLE app_settings_audit (
                    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    key text NOT NULL,
                    operation varchar(6) NOT NULL CHECK (operation IN ('insert', 'update', 'delete')),
                    changed_at timestamptz NOT NULL DEFAULT now(),
                    changed_by_id integer REFERENCES users (id) ON DELETE SET NULL,
                    old_value text,
                    new_value text
                );
                CREATE INDEX ix_app_settings_audit_changed_at ON app_settings_audit (changed_at);
                CREATE FUNCTION audit_app_setting() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' AND OLD.value IS NOT DISTINCT FROM NEW.value THEN RETURN NULL; END IF;
                    INSERT INTO app_settings_audit (key, operation, changed_by_id, old_value, new_value)
                    VALUES (CASE WHEN TG_OP = 'DELETE' THEN OLD.key ELSE NEW.key END, lower(TG_OP),
                            nullif(current_setting('taxi.user_id', true), '')::integer,
                            CASE WHEN TG_OP <> 'INSERT' THEN OLD.value END,
                            CASE WHEN TG_OP <> 'DELETE' THEN NEW.value END);
                    RETURN NULL;
                END $$;
                CREATE TRIGGER trg_app_settings_audit AFTER INSERT OR UPDATE OR DELETE ON app_settings
                    FOR EACH ROW EXECUTE FUNCTION audit_app_setting();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER trg_app_settings_audit ON app_settings;
                DROP FUNCTION audit_app_setting();
                DROP TABLE app_settings_audit;
                DROP TRIGGER trg_company_categories_audit ON company_categories;
                DROP FUNCTION audit_company_category();
                DROP TABLE company_categories_audit;
                DROP TRIGGER trg_invoice_settings_audit ON invoice_settings;
                DROP TABLE invoice_settings_audit;
                DROP TRIGGER trg_payment_types_audit ON payment_types;
                DROP TABLE payment_types_audit;
                """);
        }
    }
}
