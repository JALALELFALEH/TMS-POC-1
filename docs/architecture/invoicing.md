# P4-B invoice engine

Use `/api/v1/invoices` to create free-form invoices for an existing active customer in the selected company. Invoices do not require an operational document. The invoice engine is part of the existing modular monolith. It does not implement payments, cancellation, credit notes, transport, PDF generation or accounting. `INVOICE_APPROVAL` is reserved for P9.

## Lifecycle and customer snapshot

A draft has a concurrency version, calculated totals and no final number or snapshot. An update checks the expected version and recalculates authoritative amounts. A draft cannot retain an inactive customer on a successful update, but an authorized update can replace it with an active one.

Validation is the only transition. It checks the current version, draft state, active customer and financial amounts; captures the reference, company name, billing address and tax identifier; and applies the [annual number](invoice-numbering.md). The validated invoice retains its snapshot when the live customer changes. Invoice writes do not change customer records.

Customer and invoice mutations take the same tenant write lock. If deactivation commits first, validation rejects the inactive customer. If validation commits first, the validated snapshot stays unchanged after deactivation. Tenant entitlement revocation uses the same lock. A successful validation that acquired it first can complete; subsequent mutations after a committed revoke are denied. A global catalogue deactivation is observed on subsequent commercial decisions; it does not cancel requests that passed their entitlement check.

## Authorization and access after revocation

All operations require an active account and tenant membership. Creation, update and validation also require an effective, implemented `INVOICING` entitlement and their corresponding permission. Tenant role delegation applies the same availability check for new grants. The platform role does not grant invoice access.

`invoices.read` is a separate historical policy. An authorized member can use it to consult retained validated invoices and drafts after a commercial revoke. A disabled tenant or inactive membership still denies access. Reactivation does not change invoice data.

## HTTP contract

| Method and route | Permission | Successful result |
|---|---|---|
| `GET /api/v1/invoices` | `invoices.read` | Bounded page of headers |
| `GET /api/v1/invoices/{id}` | `invoices.read` | Invoice header, ordered lines and billing snapshot if validated |
| `POST /api/v1/invoices` | `invoices.create` | `201` with original creation receipt and `Location` |
| `PATCH /api/v1/invoices/{id}` | `invoices.update` | `200` after versioned draft update |
| `POST /api/v1/invoices/{id}/validate` | `invoices.validate` | `200` with original validation receipt |

Include the session cookie and antiforgery token for writes. Creation and validation also require an [idempotency key](financial-idempotency.md). Updates and validation require the expected `concurrencyVersion`. See [financial calculations](financial-calculations.md) for amounts and decimal strings. Do not send tenant ownership, lifecycle fields, invoice numbers, actors, totals or billing snapshot in a request body. Resource IDs outside the selected tenant are treated as absent.

Filter lists by `customerId`, `status` (`Draft` or `Validated`), exact `invoiceNumber`, inclusive `fromDate` and `throughDate`, or a combination. The server sorts by invoice date descending and ID ascending, defaults to page size 25, and limits each page to 100. Use `hasMore` to decide whether to request another page. List items contain headers; details include ordered lines. For updates, supplying `lines` replaces the line list; omitted or null editable values leave their previous values unchanged.

Invalid inputs and antiforgery requests return `400`; expired or missing sessions return `401`; missing membership, authorization or commercial access returns `403`. An inaccessible or absent invoice or customer returns `404`. A stale version, inactive customer, incompatible replay, validated invoice update, or exhausted counter returns `409`.

## PostgreSQL protections

| Table | Key and relationships | Runtime permissions |
|---|---|---|
| `invoices` | Tenant and invoice ID; tenant-aware customer FK; global actor FKs; unique tenant and non-null invoice number | Read, insert and update selected mutable columns; no delete |
| `invoice_lines` | Tenant and line ID; tenant-aware invoice FK; unique position per tenant/invoice | Read, insert, update selected input/amount columns and delete while the parent is a draft |
| `invoice_number_counters` | Tenant and numbering year | Read, insert and update the counter value |
| `invoice_idempotency` | Tenant, actor, operation and key; tenant-aware invoice FK | Read and insert; no update or delete |

All four tables use forced RLS with `USING` and `WITH CHECK` bound to the transaction-local tenant identifier. Without a valid tenant scope, access fails closed even if EF filters are disabled. The migration role owns the structures; runtime lacks ownership, RLS bypass, DDL, and trigger-disabling rights. There is no platform business-data policy. Tenant-prefixed indexes support the list, status and customer queries.

The invoice header trigger requires a draft on insert and blocks all updates and deletes of finalized headers. The invoice line trigger locks the parent before checking whether it can accept a change; it rejects all inserts, updates and deletes of finalized lines. Runtime cannot change line ownership, positions, or parent IDs. SQL checks enforce field bounds, line formulas, and draft/validated metadata consistency. Deferred triggers check contiguous positions, line count and all three summed amounts against the header before commit. The API separately rejects excessive source precision before PostgreSQL applies a column's numeric scale.

All financial mutations use the existing tenant transaction. The lock order is tenant first, then the invoice/customer work, and lastly the tenant/year counter for validation. Update and validation check the same optimistic version, and EF includes that version in its write predicate. Successful audit events persist in the same transaction. Audit entries contain actor, tenant, target, action, UTC timestamp, outcome and correlation, with the final number on validation. The customer snapshot stays out of the audit record. Authorization denials use the existing denial stream. The API returns a successful result only after the transaction commits.
