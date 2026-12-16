\set ON_ERROR_STOP on
BEGIN;
-- Run only through the P8 fixture operator. No triggers, grants or settings are changed.
SELECT set_config('p8.seed', :'seed', true), set_config('p8.tenants', :'tenants', true),
       set_config('p8.invoices', :'invoices', true);
DO $$ BEGIN
  IF current_database() <> 'tmspro_poc01' OR current_user <> 'tmspro_poc_bootstrap'
     OR current_setting('p8.tenants')::int NOT BETWEEN 2 AND 100
     OR current_setting('p8.invoices')::int NOT BETWEEN 10000 AND 1000000
     OR EXISTS (SELECT FROM tmspro.invoices)
     OR EXISTS (SELECT FROM tmspro.tenants WHERE code LIKE 'P8-%')
     OR NOT EXISTS (SELECT FROM tmspro.users WHERE "NormalizedEmail" = 'ADMIN-A@EXAMPLE.TEST' AND "PasswordHash" IS NOT NULL)
  THEN RAISE EXCEPTION 'Expected a fresh migrated and seeded P8 fixture'; END IF;
END $$;

CREATE FUNCTION pg_temp.p8id(kind text, tenant int, n int) RETURNS uuid LANGUAGE sql STABLE AS $$
  SELECT md5(current_setting('p8.seed') || ':' || kind || ':' || tenant || ':' || n)::uuid
$$;
CREATE TEMP TABLE p8_t ON COMMIT DROP AS
SELECT t, pg_temp.p8id('tenant',t,0) id,
       CASE WHEN t=1 THEN :invoices * 6/10
            ELSE (:invoices-:invoices*6/10)/(:tenants-1) +
              (t <= 1 + (:invoices-:invoices*6/10)%(:tenants-1))::int END AS n
FROM generate_series(1,:tenants) t;
INSERT INTO tmspro.tenants SELECT id, 'P8-'||t, 'Fictional P8 Company '||t, true, now(), now() FROM p8_t;
INSERT INTO tmspro.users ("Id","IsActive","UserName","NormalizedUserName","Email","NormalizedEmail",
   "EmailConfirmed","PasswordHash","SecurityStamp","ConcurrencyStamp","PhoneNumberConfirmed","TwoFactorEnabled","LockoutEnabled","AccessFailedCount")
SELECT pg_temp.p8id('user',0,u), true, email, upper(email), email, upper(email), true, seed."PasswordHash",
       pg_temp.p8id('stamp',0,u)::text, pg_temp.p8id('concurrency',0,u)::text, false,false,true,0
FROM generate_series(1,200) u CROSS JOIN LATERAL (SELECT 'p8-'||u||'@example.test' AS email) e
CROSS JOIN tmspro.users seed WHERE seed."NormalizedEmail"='ADMIN-A@EXAMPLE.TEST';
INSERT INTO tmspro.memberships
SELECT id,pg_temp.p8id('user',0,u),'Fictional P8 Operator '||u,true FROM p8_t CROSS JOIN generate_series(1,200) u;
INSERT INTO tmspro.roles SELECT id,pg_temp.p8id('role',t,0),'P8 operator','P8 OPERATOR',false FROM p8_t;
INSERT INTO tmspro.role_permissions
SELECT id,pg_temp.p8id('role',t,0),p."Code" FROM p8_t CROSS JOIN tmspro.permissions p
WHERE p."Code" IN ('tenant.profile.read','clients.read','clients.create','clients.update','invoices.read',
                    'invoices.create','invoices.update','invoices.validate','payments.read','payments.create');
INSERT INTO tmspro.user_roles SELECT id,pg_temp.p8id('user',0,u),pg_temp.p8id('role',t,0)
FROM p8_t CROSS JOIN generate_series(1,200) u;
INSERT INTO tmspro.tenant_features
 ("TenantId","FeatureId","IsEnabled","ConfigurationSchemaVersion","GrantedByUserId","UpdatedByUserId","CreatedAtUtc","UpdatedAtUtc","Version")
SELECT id, f."Id",true,f."ConfigurationSchemaVersion",a."UserId",a."UserId",now(),now(),1
FROM p8_t CROSS JOIN tmspro.features f CROSS JOIN tmspro.platform_administrators a
WHERE f."Code" IN ('INVOICING','PAYMENTS','PARTIAL_PAYMENTS');

INSERT INTO tmspro.clients ("TenantId","Id","Reference","CompanyName","IsActive","CreatedAtUtc","UpdatedAtUtc","ConcurrencyVersion")
SELECT id,pg_temp.p8id('customer',t,c),'P8-C-'||c,'Fictional '||CASE WHEN c%4=0 THEN 'Atlas' ELSE 'Coastal' END||' Client '||c,
       c%10<>0,now(),now(),1 FROM p8_t CROSS JOIN LATERAL generate_series(1, greatest(100,n/10)) c;

CREATE TEMP TABLE p8_i ON COMMIT DROP AS
SELECT t,id tid,i,pg_temp.p8id('invoice',t,i) iid,
       pg_temp.p8id('customer',t,CASE WHEN i%math=0 THEN 1 WHEN i%math%10=0 THEN i%math+1 ELSE i%math END) cid,
       pg_temp.p8id('user',0,1+i%200) actor,
       DATE '2024-01-01' + (i*71%900) AS day,
       1+(i*31%10) lines, i%20>=3 validated, i%4 disposition
FROM p8_t CROSS JOIN LATERAL (SELECT greatest(100,n/10) AS math) m
CROSS JOIN LATERAL generate_series(1,n) i;

-- Quantity 1, price 100.0000 MAD and 20% tax: exact under the approved line rounding policy.
INSERT INTO tmspro.invoices ("TenantId","Id","CustomerId","Currency","Status","InvoiceDate","TotalExcludingTax",
 "TotalTax","TotalIncludingTax","CreatedAtUtc","UpdatedAtUtc","CreatedByUserId","ConcurrencyVersion")
SELECT tid,iid,cid,'MAD','Draft',day,lines*100,lines*20,lines*120,day,day,actor,1 FROM p8_i;
INSERT INTO tmspro.invoice_lines ("TenantId","Id","InvoiceId","Position","Description","Quantity","UnitPriceExcludingTax",
 "TaxRate","LineTotalExcludingTax","LineTaxAmount","LineTotalIncludingTax")
SELECT tid,pg_temp.p8id('line',t,i*10+p),iid,p,'Fictional service '||p,1,100,20,100,20,120
FROM p8_i CROSS JOIN LATERAL generate_series(1,lines) p;

CREATE TEMP TABLE p8_v ON COMMIT DROP AS
SELECT *,extract(year FROM day)::int yr,
       row_number() OVER (PARTITION BY tid,extract(year FROM day) ORDER BY day,i)::int seq
FROM p8_i WHERE validated;
UPDATE tmspro.invoices h SET "Status"='Validated',"InvoiceNumber"='FAC-'||yr||'-'||lpad(seq::text,6,'0'),
  "CustomerBillingSnapshot"=jsonb_build_object('reference',c."Reference",'companyName',c."CompanyName",
    'billingAddress',c."BillingAddress",'taxIdentifier',c."TaxIdentifier"),
  "ValidatedAtUtc"=day,"ValidatedByUserId"=actor,"ConcurrencyVersion"=2
FROM p8_v v JOIN tmspro.clients c ON (c."TenantId",c."Id")=(v.tid,v.cid) WHERE (h."TenantId",h."Id")=(tid,iid);
INSERT INTO tmspro.invoice_number_counters SELECT tid,yr,max(seq) FROM p8_v GROUP BY tid,yr;

INSERT INTO tmspro.audit_log ("Id","ActorId","TenantId","Action","TargetId","OccurredAt","Outcome","CorrelationId","NewValue")
SELECT pg_temp.p8id('audit-'||op,t,i),actor,tid,op,iid,day,'success','p8-seed',
       CASE WHEN op='invoice.validate' THEN jsonb_build_object('invoiceNumber',h."InvoiceNumber") END
FROM p8_i JOIN tmspro.invoices h ON (h."TenantId",h."Id")=(tid,iid)
CROSS JOIN (VALUES ('invoice.create'),('invoice.validate')) x(op)
WHERE op='invoice.create' OR validated;
-- Fixture-only keys/fingerprints; response headers have the normal serialized shape.
INSERT INTO tmspro.invoice_idempotency
SELECT tid,actor,op,'p8-seed-'||op||'-'||iid,sha256(convert_to(op||iid,'UTF8')),iid,
  jsonb_build_object('id',iid,'customerId',cid,'invoiceDate',day,'currency','MAD',
    'status', CASE WHEN op='invoices.create' THEN 'Draft' ELSE 'Validated' END,
    'invoiceNumber',CASE WHEN op='invoices.validate' THEN h."InvoiceNumber" END,
    'totalExcludingTax',to_char(lines*100,'FM999990.00'),'totalTax',to_char(lines*20,'FM999990.00'),
    'totalIncludingTax',to_char(lines*120,'FM999990.00'),
    'createdAtUtc',day::timestamptz,'updatedAtUtc',day::timestamptz,
    'validatedAtUtc',CASE WHEN op='invoices.validate' THEN day::timestamptz END,
    'concurrencyVersion', CASE WHEN op='invoices.create' THEN 1 ELSE 2 END),day
FROM p8_i JOIN tmspro.invoices h ON (h."TenantId",h."Id")=(tid,iid)
CROSS JOIN (VALUES ('invoices.create'),('invoices.validate')) x(op)
WHERE op='invoices.create' OR validated;

-- Isolated bootstrap bulk fixture insert, not API throughput. Deferred payment evidence and immutability remain enabled.
SELECT (:invoices >= 100000) AS large_dataset \gset
\if :large_dataset
-- Fixture aid inside the seeding transaction, removed before any workload.
CREATE INDEX p8_fixture_audit_lookup ON tmspro.audit_log ("TenantId","TargetId","ActorId")
WHERE "Action"='payment.create' AND "Outcome"='success';
\endif
CREATE TEMP TABLE p8_p ON COMMIT DROP AS
SELECT tid,iid,actor,day+p AS day,pg_temp.p8id('payment',t,i*2+p) pid,
       (lines*CASE WHEN disposition IN (1,3) THEN 60 ELSE 120 END)::numeric(19,2) amount,
       disposition IN (1,3) AND p=1 partial
FROM p8_v CROSS JOIN LATERAL generate_series(1, CASE disposition WHEN 0 THEN 0 WHEN 3 THEN 2 ELSE 1 END) p;
DO $seed$
DECLARE scope uuid;
BEGIN
  FOR scope IN SELECT id FROM p8_t ORDER BY t LOOP
    PERFORM set_config('app.tenant_id',scope::text,true);
    SET CONSTRAINTS tmspro.payment_evidence DEFERRED;
    INSERT INTO tmspro.payments ("TenantId","Id","InvoiceId","Amount","Currency","PaymentDate","PaymentMethod","CreatedAtUtc","CreatedByUserId")
    SELECT tid,pid,iid,amount,'MAD',day,'BankTransfer',day,actor FROM p8_p WHERE tid=scope;
    INSERT INTO tmspro.payment_idempotency
    SELECT tid,actor,'p8-seed-payment-'||pid,sha256(convert_to(pid::text,'UTF8')),pid,partial,day FROM p8_p WHERE tid=scope;
    INSERT INTO tmspro.audit_log ("Id","ActorId","TenantId","Action","TargetId","OccurredAt","Outcome","CorrelationId","NewValue")
    SELECT md5('p8-audit-'||pid)::uuid,actor,tid,'payment.create',pid,day,'success','p8-seed',
           jsonb_build_object('invoiceId',iid,'paymentId',pid,'amount',amount::text,'currency','MAD') FROM p8_p WHERE tid=scope;
    SET CONSTRAINTS tmspro.payment_evidence IMMEDIATE;
  END LOOP;
END
$seed$;
\if :large_dataset
DROP INDEX tmspro.p8_fixture_audit_lookup;
\endif
COMMIT;
ANALYZE;
