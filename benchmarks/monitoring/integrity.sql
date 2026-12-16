\set ON_ERROR_STOP on
BEGIN READ ONLY;
WITH lines AS (
    SELECT "TenantId","InvoiceId",count(*) n,max("Position") p,sum("LineTotalExcludingTax") net,
           sum("LineTaxAmount") tax,sum("LineTotalIncludingTax") gross
    FROM tmspro.invoice_lines GROUP BY 1,2
), paid AS (
    SELECT "TenantId","InvoiceId",sum("Amount") amount FROM tmspro.payments GROUP BY 1,2
), numbered AS (
    SELECT "TenantId",extract(year FROM "InvoiceDate")::int y,count(*) n,
           max(right("InvoiceNumber",6)::integer) seq
    FROM tmspro.invoices WHERE "Status"='Validated' GROUP BY 1,2
), bad AS (
    SELECT 'invoice_lines' kind,count(*) n FROM tmspro.invoices i LEFT JOIN lines l
      ON (l."TenantId",l."InvoiceId")=(i."TenantId",i."Id")
    WHERE l.n IS NULL OR n<>p OR (net,tax,gross)<>(i."TotalExcludingTax",i."TotalTax",i."TotalIncludingTax")
    UNION ALL SELECT 'line_rounding',count(*) FROM tmspro.invoice_lines
    WHERE "LineTotalExcludingTax"<>round("Quantity"*"UnitPriceExcludingTax",2)
        OR "LineTaxAmount"<>round("LineTotalExcludingTax"*"TaxRate"/100,2)
        OR "LineTotalIncludingTax"<>"LineTotalExcludingTax"+"LineTaxAmount"
    UNION ALL SELECT 'overpaid_or_not_validated',count(*) FROM paid p LEFT JOIN tmspro.invoices i
      ON (p."TenantId",p."InvoiceId")=(i."TenantId",i."Id")
    WHERE i."Id" IS NULL OR i."Status"<>'Validated' OR p.amount>i."TotalIncludingTax"
    UNION ALL SELECT 'counter',count(*) FROM numbered i FULL JOIN tmspro.invoice_number_counters c
      ON (i."TenantId",i.y)=(c."TenantId",c."NumberingYear")
    WHERE i.n IS DISTINCT FROM i.seq OR i.seq IS DISTINCT FROM c."LastAllocatedNumber"
    UNION ALL SELECT 'duplicates',count(*) FROM (
      SELECT 1 FROM tmspro.invoices WHERE "Status"='Validated' GROUP BY "TenantId","InvoiceNumber" HAVING count(*)>1
      UNION ALL SELECT 1 FROM tmspro.payment_idempotency GROUP BY "TenantId","PaymentId" HAVING count(*)<>1
      UNION ALL SELECT 1 FROM tmspro.invoice_idempotency GROUP BY "TenantId","InvoiceId","Operation" HAVING count(*)<>1
    ) x
    UNION ALL SELECT 'payment_evidence',count(*) FROM tmspro.payments p
    LEFT JOIN tmspro.invoices i ON (p."TenantId",p."InvoiceId")=(i."TenantId",i."Id")
    LEFT JOIN tmspro.payment_idempotency r ON (r."TenantId",r."PaymentId",r."ActorId")=(p."TenantId",p."Id",p."CreatedByUserId")
    LEFT JOIN tmspro.audit_log a ON (a."TenantId",a."TargetId",a."ActorId")=(p."TenantId",p."Id",p."CreatedByUserId")
      AND a."Action"='payment.create' AND a."Outcome"='success'
      AND a."NewValue"->>'invoiceId'=p."InvoiceId"::text AND a."NewValue"->>'amount'=p."Amount"::text
      AND a."NewValue"->>'currency'=p."Currency"
    WHERE r."PaymentId" IS NULL OR a."Id" IS NULL OR p."Currency"<>i."Currency" OR p."PaymentDate"<i."InvoiceDate"
    UNION ALL SELECT 'duplicate_payment_audit',count(*) FROM (
      SELECT 1 FROM tmspro.audit_log WHERE "Action"='payment.create' AND "Outcome"='success'
      GROUP BY "TenantId","TargetId" HAVING count(*)<>1
    ) x
    UNION ALL SELECT 'invoice_evidence',count(*) FROM tmspro.invoices i CROSS JOIN (VALUES ('create'),('validate')) op(code)
    LEFT JOIN tmspro.invoice_idempotency r ON (r."TenantId",r."InvoiceId")=(i."TenantId",i."Id")
      AND r."Operation"='invoices.'||op.code
      AND r."ActorId"=CASE WHEN op.code='create' THEN i."CreatedByUserId" ELSE i."ValidatedByUserId" END
    LEFT JOIN tmspro.audit_log a ON (a."TenantId",a."TargetId",a."ActorId")=(i."TenantId",i."Id",r."ActorId")
      AND a."Action"='invoice.'||op.code AND a."Outcome"='success'
    WHERE (op.code='create' OR i."Status"='Validated')
      AND (r."InvoiceId" IS NULL OR a."Id" IS NULL OR r."Response"->>'id' IS DISTINCT FROM i."Id"::text)
    UNION ALL SELECT 'cross_tenant_customer',count(*) FROM tmspro.invoices i LEFT JOIN tmspro.clients c
      ON (i."TenantId",i."CustomerId")=(c."TenantId",c."Id") WHERE c."Id" IS NULL
    UNION ALL SELECT 'fixture_index_present',count(*) FROM pg_class
    WHERE relnamespace='tmspro'::regnamespace AND relname='p8_fixture_audit_lookup'
    UNION ALL SELECT 'missing_forced_rls',14-count(*) FROM pg_class WHERE relnamespace='tmspro'::regnamespace
      AND relrowsecurity AND relforcerowsecurity AND relname IN ('tenant_isolation_records','tenant_isolation_links',
      'memberships','roles','role_permissions','user_roles','tenant_features','clients','invoices','invoice_lines',
      'invoice_number_counters','invoice_idempotency','payments','payment_idempotency')
    UNION ALL SELECT 'runtime_privileges',count(*) FROM pg_roles WHERE rolname='tmspro_poc_runtime' AND
      (rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR
      pg_has_role(rolname,'tmspro_poc_migration','MEMBER') OR has_schema_privilege(rolname,'tmspro','CREATE') OR
      has_table_privilege(rolname,'tmspro.payments','INSERT,UPDATE,DELETE,TRUNCATE') OR
      has_table_privilege(rolname,'tmspro.payment_idempotency','UPDATE,DELETE,TRUNCATE'))
    UNION ALL SELECT 'guards',5-count(*) FROM pg_trigger WHERE NOT tgisinternal AND tgenabled='O'
      AND (tgrelid,tgname) IN (('tmspro.invoices'::regclass,'invoice_header_guard'),
      ('tmspro.invoice_lines'::regclass,'invoice_line_guard'),('tmspro.payments'::regclass,'posted_payment'),
      ('tmspro.payments'::regclass,'payment_evidence'),('tmspro.payment_idempotency'::regclass,'posted_receipt'))
)
SELECT jsonb_build_object(
  'violations',(SELECT jsonb_object_agg(kind,n) FROM bad),
  'counts', jsonb_build_object('invoices',(SELECT count(*) FROM tmspro.invoices),
  'validated',(SELECT count(*) FROM tmspro.invoices WHERE "Status"='Validated'),
  'lines',(SELECT count(*) FROM tmspro.invoice_lines),'payments',(SELECT count(*) FROM tmspro.payments),
  'invoiceReceipts',(SELECT count(*) FROM tmspro.invoice_idempotency),'paymentReceipts',(SELECT count(*) FROM tmspro.payment_idempotency),
  'audit',(SELECT count(*) FROM tmspro.audit_log),'customers',(SELECT count(*) FROM tmspro.clients),
  'benchmarkTenants',(SELECT count(*) FROM tmspro.tenants WHERE code LIKE 'P8-%'),
  'seedInvoices',(SELECT count(*) FROM tmspro.invoice_idempotency WHERE "Operation"='invoices.create' AND "Key" LIKE 'p8-seed-%'),
  'seedPayments',(SELECT count(*) FROM tmspro.payment_idempotency WHERE "Key" LIKE 'p8-seed-payment-%'),
  'databaseBytes',pg_database_size(current_database())));
COMMIT;
