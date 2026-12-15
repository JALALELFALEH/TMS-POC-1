namespace TmsPro.Infrastructure.Invoices;

internal static class InvoiceSql
{
    internal const string Install = """
        DO $scope$
        DECLARE relation text;
        BEGIN
            FOREACH relation IN ARRAY ARRAY['invoices','invoice_lines','invoice_number_counters','invoice_idempotency']
            LOOP
                EXECUTE format('ALTER TABLE tmspro.%I ENABLE ROW LEVEL SECURITY', relation);
                EXECUTE format('ALTER TABLE tmspro.%I FORCE ROW LEVEL SECURITY', relation);
                EXECUTE format('REVOKE ALL ON tmspro.%I FROM PUBLIC', relation);
                EXECUTE format('CREATE POLICY invoice_tenant_scope ON tmspro.%I TO tmspro_poc_runtime, tmspro_poc_migration
                    USING ("TenantId" = (SELECT tmspro.active_tenant_id()))
                    WITH CHECK ("TenantId" = (SELECT tmspro.active_tenant_id()))', relation);
            END LOOP;
        END
        $scope$;

        GRANT SELECT, INSERT ON tmspro.invoices, tmspro.invoice_lines,
            tmspro.invoice_number_counters, tmspro.invoice_idempotency TO tmspro_poc_runtime;
        GRANT UPDATE ("CustomerId", "InvoiceDate", "TotalExcludingTax", "TotalTax", "TotalIncludingTax",
            "Status", "InvoiceNumber", "CustomerBillingSnapshot", "UpdatedAtUtc", "ValidatedAtUtc",
            "ValidatedByUserId", "ConcurrencyVersion") ON tmspro.invoices TO tmspro_poc_runtime;
        GRANT UPDATE ("Description", "Quantity", "UnitPriceExcludingTax", "TaxRate", "LineTotalExcludingTax",
            "LineTaxAmount", "LineTotalIncludingTax"), DELETE ON tmspro.invoice_lines TO tmspro_poc_runtime;
        GRANT UPDATE ("LastAllocatedNumber") ON tmspro.invoice_number_counters TO tmspro_poc_runtime;

        CREATE FUNCTION tmspro.guard_invoice_header() RETURNS trigger
        LANGUAGE plpgsql SET search_path = pg_catalog AS $guard$
        BEGIN
            IF TG_OP = 'INSERT' THEN
                IF NEW."Status" <> 'Draft' THEN
                    RAISE EXCEPTION 'An invoice must start as a draft' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END IF;
            IF OLD."Status" = 'Validated' THEN
                RAISE EXCEPTION 'Validated invoice headers are immutable' USING ERRCODE = '23514';
            END IF;
            IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
            RETURN NEW;
        END
        $guard$;
        CREATE TRIGGER invoice_header_guard BEFORE INSERT OR UPDATE OR DELETE ON tmspro.invoices
            FOR EACH ROW EXECUTE FUNCTION tmspro.guard_invoice_header();

        CREATE FUNCTION tmspro.guard_invoice_line() RETURNS trigger
        LANGUAGE plpgsql SET search_path = pg_catalog AS $guard$
        DECLARE parent_tenant uuid;
        DECLARE parent_id uuid;
        DECLARE parent_status text;
        BEGIN
            IF TG_OP = 'INSERT' THEN
                parent_tenant := NEW."TenantId";
                parent_id := NEW."InvoiceId";
            ELSE
                parent_tenant := OLD."TenantId";
                parent_id := OLD."InvoiceId";
            END IF;
            SELECT i."Status" INTO parent_status
                FROM tmspro.invoices i WHERE i."TenantId" = parent_tenant AND i."Id" = parent_id
                FOR NO KEY UPDATE;
            IF parent_status = 'Validated' THEN
                RAISE EXCEPTION 'Validated invoice lines are immutable' USING ERRCODE = '23514';
            END IF;
            IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
            RETURN NEW;
        END
        $guard$;
        CREATE TRIGGER invoice_line_guard BEFORE INSERT OR UPDATE OR DELETE ON tmspro.invoice_lines
            FOR EACH ROW EXECUTE FUNCTION tmspro.guard_invoice_line();

        CREATE FUNCTION tmspro.check_invoice_totals() RETURNS trigger
        LANGUAGE plpgsql SET search_path = pg_catalog AS $check$
        DECLARE invoice_tenant uuid;
        DECLARE invoice_id uuid;
        DECLARE consistent boolean;
        BEGIN
            IF TG_TABLE_NAME = 'invoices' THEN
                invoice_tenant := NEW."TenantId";
                invoice_id := NEW."Id";
            ELSIF TG_OP = 'DELETE' THEN
                invoice_tenant := OLD."TenantId";
                invoice_id := OLD."InvoiceId";
            ELSE
                invoice_tenant := NEW."TenantId";
                invoice_id := NEW."InvoiceId";
            END IF;
            SELECT amounts.line_count BETWEEN 1 AND 100
                AND amounts.line_count = amounts.last_position
                AND i."TotalExcludingTax" = amounts.net
                AND i."TotalTax" = amounts.tax
                AND i."TotalIncludingTax" = amounts.gross
            INTO consistent
            FROM tmspro.invoices i
            CROSS JOIN LATERAL (
                SELECT count(*) AS line_count, max(l."Position") AS last_position,
                    sum(l."LineTotalExcludingTax") AS net, sum(l."LineTaxAmount") AS tax,
                    sum(l."LineTotalIncludingTax") AS gross
                FROM tmspro.invoice_lines l
                WHERE l."TenantId" = i."TenantId" AND l."InvoiceId" = i."Id"
            ) amounts
            WHERE i."TenantId" = invoice_tenant AND i."Id" = invoice_id;
            IF FOUND AND consistent IS DISTINCT FROM true THEN
                RAISE EXCEPTION 'Invoice totals or line positions are inconsistent' USING ERRCODE = '23514';
            END IF;
            RETURN NULL;
        END
        $check$;
        CREATE CONSTRAINT TRIGGER invoice_header_totals AFTER INSERT OR UPDATE ON tmspro.invoices
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION tmspro.check_invoice_totals();
        CREATE CONSTRAINT TRIGGER invoice_line_totals AFTER INSERT OR UPDATE OR DELETE ON tmspro.invoice_lines
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION tmspro.check_invoice_totals();

        REVOKE ALL ON FUNCTION tmspro.guard_invoice_header(), tmspro.guard_invoice_line(),
            tmspro.check_invoice_totals() FROM PUBLIC;

        INSERT INTO tmspro.permissions ("Code") VALUES
            ('invoices.read'), ('invoices.create'), ('invoices.update'), ('invoices.validate');
        UPDATE tmspro.features SET "IsImplemented"=true, "UpdatedAtUtc"=now() WHERE "Code"='INVOICING';
        INSERT INTO tmspro.feature_permissions ("FeatureId", "PermissionCode")
            SELECT f."Id", permission.code FROM tmspro.features f
            CROSS JOIN (VALUES ('invoices.create'), ('invoices.update'), ('invoices.validate')) AS permission(code)
            WHERE f."Code"='INVOICING';

        CREATE POLICY invoice_admin_backfill ON tmspro.roles FOR SELECT TO tmspro_poc_migration USING ("IsAdministrator");
        CREATE POLICY invoice_grant_backfill ON tmspro.role_permissions FOR INSERT TO tmspro_poc_migration
            WITH CHECK ("PermissionCode" IN ('invoices.read','invoices.create','invoices.update','invoices.validate'));
        INSERT INTO tmspro.role_permissions ("TenantId", "RoleId", "PermissionCode")
            SELECT r."TenantId", r."Id", permission.code FROM tmspro.roles r
            CROSS JOIN (VALUES ('invoices.read'), ('invoices.create'), ('invoices.update'), ('invoices.validate')) AS permission(code)
            WHERE r."IsAdministrator";
        DROP POLICY invoice_grant_backfill ON tmspro.role_permissions;
        DROP POLICY invoice_admin_backfill ON tmspro.roles;
        """;
}
