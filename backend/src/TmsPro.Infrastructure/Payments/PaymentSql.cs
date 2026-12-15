namespace TmsPro.Infrastructure.Payments;

internal static class PaymentSql
{
    internal const string Install = """
        ALTER TABLE tmspro.payments ENABLE ROW LEVEL SECURITY;
        ALTER TABLE tmspro.payments FORCE ROW LEVEL SECURITY;
        ALTER TABLE tmspro.payment_idempotency ENABLE ROW LEVEL SECURITY;
        ALTER TABLE tmspro.payment_idempotency FORCE ROW LEVEL SECURITY;
        CREATE POLICY payment_scope ON tmspro.payments TO tmspro_poc_runtime,tmspro_poc_migration
            USING ("TenantId" = (SELECT tmspro.active_tenant_id()))
            WITH CHECK ("TenantId" = (SELECT tmspro.active_tenant_id())
                AND "CreatedByUserId" = (SELECT tmspro.request_actor_id()));
        CREATE POLICY receipt_scope ON tmspro.payment_idempotency TO tmspro_poc_runtime,tmspro_poc_migration
            USING ("TenantId" = (SELECT tmspro.active_tenant_id()))
            WITH CHECK ("TenantId" = (SELECT tmspro.active_tenant_id())
                AND "ActorId" = (SELECT tmspro.request_actor_id()));
        REVOKE ALL ON tmspro.payments,tmspro.payment_idempotency FROM PUBLIC,tmspro_poc_runtime;
        GRANT SELECT ON tmspro.payments TO tmspro_poc_runtime;
        GRANT SELECT,INSERT ON tmspro.payment_idempotency TO tmspro_poc_runtime;

        CREATE FUNCTION tmspro.reject_payment_change() RETURNS trigger
        LANGUAGE plpgsql SET search_path = pg_catalog AS $$
        BEGIN
            RAISE EXCEPTION 'Posted payments and receipts are immutable' USING ERRCODE='23514';
        END $$;
        CREATE TRIGGER posted_payment BEFORE UPDATE OR DELETE ON tmspro.payments
            FOR EACH ROW EXECUTE FUNCTION tmspro.reject_payment_change();
        CREATE TRIGGER posted_receipt BEFORE UPDATE OR DELETE ON tmspro.payment_idempotency
            FOR EACH ROW EXECUTE FUNCTION tmspro.reject_payment_change();

        -- Only runtime insertion path. Check uncoerced numeric scale before NUMERIC(19,2).
        CREATE FUNCTION tmspro.post_payment(pid uuid, invoice_id uuid, amount numeric, currency text,
            paid_on date, method text, reference_text text, notes_text text)
        RETURNS void LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog AS $$
        DECLARE
            tid uuid := tmspro.active_tenant_id();
            actor uuid := tmspro.request_actor_id();
            total numeric;
            paid numeric;
        BEGIN
            IF current_setting('transaction_isolation') <> 'read committed' OR
               amount IS NULL OR amount <= 0 OR scale(amount) > 2 OR amount > 199999999780000 THEN
                RAISE EXCEPTION 'Invalid posting conditions' USING ERRCODE='23514';
            END IF;
            SELECT "TotalIncludingTax" INTO total FROM tmspro.invoices
                WHERE "TenantId"=tid AND "Id"=invoice_id AND "Status"='Validated'
                  AND "Currency"=currency AND "InvoiceDate" <= paid_on FOR UPDATE;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Invoice not payable' USING ERRCODE='23514';
            END IF;
            -- Separate volatile statement: refresh the snapshot after waiting for the lock.
            SELECT coalesce(sum("Amount"),0) INTO paid FROM tmspro.payments
                WHERE "TenantId"=tid AND "InvoiceId"=invoice_id;
            IF amount > total - paid THEN
                RAISE EXCEPTION 'Payment exceeds balance' USING ERRCODE='23514';
            END IF;
            INSERT INTO tmspro.payments ("TenantId","Id","InvoiceId","Amount","Currency","PaymentDate",
                "PaymentMethod","ExternalReference","Notes","CreatedAtUtc","CreatedByUserId")
                VALUES (tid,pid,invoice_id,amount,currency,paid_on,method,reference_text,notes_text,clock_timestamp(),actor);
        END $$;

        CREATE FUNCTION tmspro.verify_payment_evidence() RETURNS trigger
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $$
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM tmspro.payment_idempotency
                WHERE "TenantId"=NEW."TenantId" AND "PaymentId"=NEW."Id" AND "ActorId"=NEW."CreatedByUserId")
                OR NOT EXISTS (SELECT 1 FROM tmspro.audit_log
                WHERE "TenantId"=NEW."TenantId" AND "TargetId"=NEW."Id" AND "ActorId"=NEW."CreatedByUserId"
                    AND "Action"='payment.create' AND "Outcome"='success'
                    AND "NewValue"->>'invoiceId'=NEW."InvoiceId"::text
                    AND "NewValue"->>'amount'=NEW."Amount"::text AND "NewValue"->>'currency'=NEW."Currency") THEN
                RAISE EXCEPTION 'Missing payment evidence' USING ERRCODE='23514';
            END IF;
            RETURN NULL;
        END $$;
        CREATE CONSTRAINT TRIGGER payment_evidence AFTER INSERT ON tmspro.payments
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION tmspro.verify_payment_evidence();
        REVOKE ALL ON FUNCTION tmspro.reject_payment_change(),tmspro.verify_payment_evidence(),
            tmspro.post_payment(uuid,uuid,numeric,text,date,text,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION tmspro.post_payment(uuid,uuid,numeric,text,date,text,text,text) TO tmspro_poc_runtime;

        INSERT INTO tmspro.permissions ("Code") VALUES ('payments.read'),('payments.create');
        UPDATE tmspro.features SET "IsImplemented"=true,"UpdatedAtUtc"=now(),
            "Description"=CASE "Code" WHEN 'PAYMENTS' THEN 'Manual invoice settlement' ELSE 'Partial invoice settlement' END
            WHERE "Code" IN ('PAYMENTS','PARTIAL_PAYMENTS');
        INSERT INTO tmspro.feature_permissions ("FeatureId","PermissionCode")
            SELECT "Id",'payments.create' FROM tmspro.features WHERE "Code"='PAYMENTS';
        CREATE POLICY payment_admin_backfill ON tmspro.roles FOR SELECT TO tmspro_poc_migration USING ("IsAdministrator");
        CREATE POLICY payment_grant_backfill ON tmspro.role_permissions FOR INSERT TO tmspro_poc_migration
            WITH CHECK ("PermissionCode" IN ('payments.read','payments.create'));
        INSERT INTO tmspro.role_permissions ("TenantId","RoleId","PermissionCode")
            SELECT r."TenantId",r."Id",p.code FROM tmspro.roles r
            CROSS JOIN (VALUES ('payments.read'),('payments.create')) p(code) WHERE r."IsAdministrator";
        DROP POLICY payment_grant_backfill ON tmspro.role_permissions;
        DROP POLICY payment_admin_backfill ON tmspro.roles;
        """;
}
