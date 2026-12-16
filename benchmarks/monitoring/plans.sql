\set ON_ERROR_STOP on
-- Run on P8 only, through the fixture operator; execute SELECTs as runtime under RLS.
BEGIN READ ONLY;
SELECT id AS p8tenant FROM tmspro.tenants WHERE code='P8-1' \gset
SELECT "Id" AS sample_invoice FROM tmspro.invoices
WHERE "TenantId"=:'p8tenant' AND "Status"='Validated' ORDER BY "InvoiceDate","Id" LIMIT 1 \gset
SELECT "Id" AS sample_payment,"CreatedByUserId" AS sample_actor FROM tmspro.payments
WHERE "TenantId"=:'p8tenant' ORDER BY "PaymentDate","Id" LIMIT 1 \gset
SELECT "Key" AS sample_key FROM tmspro.payment_idempotency
WHERE "TenantId"=:'p8tenant' AND "PaymentId"=:'sample_payment' \gset
SET LOCAL ROLE tmspro_poc_runtime;
SELECT set_config('app.tenant_id', :'p8tenant', true);
EXPLAIN (ANALYZE, BUFFERS, SETTINGS)
SELECT c.* FROM tmspro.clients c WHERE c."TenantId"=:'p8tenant'
AND (c."Reference" ILIKE '%Atlas%' OR c."CompanyName" ILIKE '%Atlas%')
ORDER BY c."Reference",c."Id" LIMIT 26;
EXPLAIN (ANALYZE, BUFFERS, SETTINGS)
SELECT i.* FROM tmspro.invoices i WHERE i."TenantId"=:'p8tenant'
ORDER BY "InvoiceDate" DESC,"Id" LIMIT 26 OFFSET 50;
EXPLAIN (ANALYZE, BUFFERS, SETTINGS)
SELECT i.* FROM tmspro.invoices i WHERE i."TenantId"=:'p8tenant' AND "Status"='Validated'
AND "InvoiceDate" BETWEEN '2025-01-01' AND '2025-12-31'
ORDER BY "InvoiceDate" DESC,"Id" LIMIT 26 OFFSET 50;
EXPLAIN (ANALYZE, BUFFERS, SETTINGS)
SELECT i.*, (SELECT coalesce(sum(p."Amount"),0) FROM tmspro.payments p
WHERE (p."TenantId",p."InvoiceId")=(i."TenantId",i."Id")) paid
FROM tmspro.invoices i WHERE ("TenantId","Id")=(:'p8tenant',:'sample_invoice');
EXPLAIN (ANALYZE, BUFFERS, SETTINGS)
SELECT p.* FROM tmspro.payments p WHERE (p."TenantId",p."InvoiceId")=(:'p8tenant',:'sample_invoice')
ORDER BY p."PaymentDate" DESC,p."Id" LIMIT 26;
EXPLAIN (ANALYZE, BUFFERS, SETTINGS)
SELECT "PaymentId" FROM tmspro.payment_idempotency
WHERE ("TenantId","ActorId","Key")=(:'p8tenant',:'sample_actor',:'sample_key');
EXPLAIN (ANALYZE, BUFFERS, SETTINGS)
SELECT "LastAllocatedNumber" FROM tmspro.invoice_number_counters WHERE ("TenantId","NumberingYear")=(:'p8tenant',2025);
-- The deferred verification function reads audit evidence as migration owner, not as runtime.
SET LOCAL ROLE tmspro_poc_migration;
EXPLAIN (ANALYZE, BUFFERS, SETTINGS)
SELECT EXISTS (SELECT FROM tmspro.audit_log WHERE ("TenantId","TargetId","ActorId")=(:'p8tenant',:'sample_payment',:'sample_actor')
AND "Action"='payment.create' AND "Outcome"='success');
ROLLBACK;
