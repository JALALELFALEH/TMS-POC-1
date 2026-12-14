# P4-B financial model proposal

**Proposal only.** P4-A changes no invoice, line, counter, idempotency or payment tables and executes no financial mutations. These are deterministic technical POC rules, not Moroccan tax, accounting or fiscal requirements. The initial deployment is two companies with two developers. The 100-company and 400,000-invoice-per-month figures are capacity hypotheses, not measured traffic or design targets for P4-A.

## Model and boundaries

Invoices are free-form and require an authorized customer, not a mission, shipment, delivery note, quotation or other transport record. All financial tables would be tenant-owned, with tenant ID first in keys and indexes; use transaction-local scope, forced RLS and minimum grants. PostgreSQL is the source of truth. No independent runtime bypass for platform operators.

| Proposed entity | Fields, keys and constraints |
|---|---|
| `Invoice` | UUID `(TenantId, Id)` PK and restricted `(TenantId, CustomerId)` FK to `clients`. `InvoiceNumber` nullable for Draft, bounded string (e.g. 32 ASCII characters); unique partial index on `(TenantId, InvoiceNumber)` where not null. `Currency` three ASCII letters, initially `MAD` only; `Status` constrained to `Draft` or `Validated`; `InvoiceDate` PostgreSQL `date` / `DateOnly`. `CustomerBillingSnapshot` versioned JSONB object containing normalized reference, company name, address and generic tax identifier as of validation; no contact fields unless a future requirement justifies them. `TotalExcludingTax`, `TotalTax`, `TotalIncludingTax` `numeric(16,2)`. `CreatedAtUtc` and `ValidatedAtUtc` `timestamptz`; `CreatedByUserId` and `ValidatedByUserId` UUIDs, restricted FKs to global Identity users, not authorization grants. `ConcurrencyVersion` positive `bigint`, optimistic token. Draft requires null number/snapshot/validation metadata and final totals. Validated requires all of them and nonnegative totals with TTC = HT + TVA. Index `(TenantId, CustomerId, InvoiceDate, Id)` for customer history and `(TenantId, Status, InvoiceDate, Id)` for listing. |
| `InvoiceLine` | UUID `(TenantId, Id)` PK; restricted tenant-aware FK `(TenantId, InvoiceId)`; unique `(TenantId, InvoiceId, Position)` (positive integer, explicit ordering). `Description` nonblank, at most 500 characters; `Quantity numeric(12,3)`, `UnitPriceExcludingTax numeric(14,4)`, `TaxRate numeric(7,4)`. `LineTotalExcludingTax`, `LineTaxAmount`, `LineTotalIncludingTax` `numeric(16,2)`, initially null in drafts; if present require nonnegative and TTC = HT + TVA. Enforce line count and cross-row consistency in the validation transaction; a row check alone cannot enforce document totals. |
| `InvoiceNumberSequence` | `(TenantId, NumberYear)` PK, tenant FK, `NumberYear` bounded to the supported date range, `LastValue bigint` in `1..999999` for the illustrative six-digit format. There is no global counter. |
| `IdempotencyRecord` | `(TenantId, Operation, Key)` PK; bounded operation code and opaque 16–128 ASCII character key. Store authenticated actor UUID, canonicalization version, SHA-256 fingerprint (`bytea` length 32), response status, non-sensitive response reference/result metadata, creation/expiry timestamps; index `(TenantId, ExpiresAt)` for scoped cleanup. Do not store raw requests, cookies, snapshots, or credentials. |

All customer/line/invoice relationships use composite tenant FKs; global identity FKs supplement, but never replace, a verified actor/membership decision. Do not cascade-delete financial history. Use DB checks for within-row invariants and design a guarded write path that prevents ordinary API edits/deletes of validated invoices and lines. DB protection of immutable financial rows should be verified independently before P4-B acceptance.

## Numeric specification

Use C# `decimal` for exact input, products, sums and rounding, with explicit bounds before calculation. PostgreSQL stores exact `NUMERIC` values. Do not allow PostgreSQL’s implicit scale coercion to substitute for input validation. `HT` is excluding tax, `TVA` is tax, and `TTC` is including tax.

| Field | Maximum accepted scale | Accepted range | Rationale |
|---|---:|---|---|
| Quantity | 3 | `0.001`–`100000.000` | Fractional services or units; no zero-quantity placeholders. |
| Unit price HT | 4 | `0.0000`–`9999999.9999` | Sub-cent unit rates without forcing fractional final monetary amounts. |
| Tax rate (percent) | 4 | `0.0000`–`100.0000` | Explicit rate input is a technical POC mechanism, not a tax catalogue. |
| Line and invoice monetary amounts | 2 | `0.00`–`99999999999999.99` | `numeric(16,2)`, ample initial document headroom with an enforceable shared limit. |

Require 1–100 lines at validation, unique positions, and valid values. Reject negative values, excess input scale (including excess trailing fractional zeros in transmitted inputs), unsupported currencies, malformed decimal strings, and out-of-range values. Check each final amount against storage bounds and use checked arithmetic; mapping either a bound violation or arithmetic overflow to a stable validation Problem Details response (proposed `422`) must happen before numbering or persistence. Do not persist a partial result.

For every line, using midpoint rounding **away from zero** to two decimals:

1. `LineHT = Round(quantity × unitPriceHT, 2, AwayFromZero)`
2. `LineTVA = Round(LineHT × taxRate / 100, 2, AwayFromZero)`
3. `LineTTC = LineHT + LineTVA`
4. `InvoiceHT = Sum(LineHT)`; `InvoiceTVA = Sum(LineTVA)`; `InvoiceTTC = InvoiceHT + InvoiceTVA`.

Tax is based on *rounded* per-line HT; mixed rates sum without another rounding pass. Totals cross-foot with displayed lines but may differ from document- or tax-bucket rounding, or from an equivalent amount split into more lines. For example, two lines each with HT `0.01` and a 50% rate produce TVA `0.02` under line rounding, versus `0.01` when rounding tax once on combined HT. Finance must approve that consequence. The backend derives and persists all final totals; it must not treat client-supplied totals as authoritative.

Use invariant base-ten JSON **strings** for decimal inputs and outputs, without exponent notation, commas, signs for prohibited negatives or localized separators. Persist final amounts with two decimal places and return canonical two-place strings. Define input OpenAPI formats/patterns and lengths alongside server validation. TypeScript should treat them as strings or branded string types, preserve input digits, and only format for display; no `Number`, `parseFloat`, binary floating arithmetic, or JSON numeric literals for authoritative financial values. A future preview must use the same backend calculation; browser-only display is advisory.

### Proposed test vectors (not executed production calculations)

| Input (quantity × HT price @ % tax) | Expected HT / TVA / TTC or rejection |
|---|---|
| `2 × 100.0000 @ 20` | `200.00 / 40.00 / 240.00` |
| `1.235 × 12.3456 @ 20` | `15.25 / 3.05 / 18.30` |
| `2 × 100 @ 20`, `0.500 × 10 @ 10` | Invoice `205.00 / 40.50 / 245.50` |
| `2 × 19.9900 @ 0` | `39.98 / 0.00 / 39.98` |
| `3 × 0.0000 @ 20` | `0.00 / 0.00 / 0.00` |
| `1 × 0.0050 @ 50` | `0.01 / 0.01 / 0.02`; both HT and tax are midpoints |
| Quantity `-1`, unit price `-0.01`, tax `-1` or tax `100.0001` | Reject each independently |
| Quantity `1.0001`, unit price `1.00001`, or tax `20.00000` | Reject excess precision independently |
| `100000.000 × 9999999.9999 @ 100.0000` | `999999999990.00 / 999999999990.00 / 1999999999980.00` |
| 50 maximum lines above | `49999999999500.00 / 49999999999500.00 / 99999999999000.00`, valid below the amount cap |
| 51 maximum lines above | TTC `101999999998980.00` exceeds the amount cap; reject the entire validation |
| Quantity `100000.001`, 101 lines, or a decimal string too large for `decimal` | Reject at input/bounds parsing; never truncate, wrap, or allocate a number |

## Lifecycle, concurrency and historical access

Drafts may be created and edited when the session, tenant membership, operation permission and effective `INVOICING` entitlement all pass. Check the customer is active for creation and again for validation; an inactive customer must not be assigned by a draft edit. Drafts have no final number. At validation, recheck scope, authorization, entitlement, version, status and active customer on the same transaction. Serialize validation with draft edits and customer state changes using the existing tenant write lock initially, plus guarded version/state writes; do not hold locks across UI interactions. In a consistent transaction, compute totals from the draft lines, capture a billing snapshot, reserve the next number, persist final state and audit without copying PII into audit, then commit. A failure rolls all these changes back. Same-invoice concurrent attempts must serialize or observe a stale version/validated state before consuming a second number.

Validated rows and lines cannot be edited or deleted via ordinary CRUD. Customer edits (or deactivation) do not update the snapshot, amounts or status. The proposed policy when `INVOICING` is ineffective: no create, draft mutation or validation; preserve existing records; permit authorized history through a separately reviewed permission and endpoint policy that does not require the mutation entitlement. Reactivation only restores eligible future operations; it does not rewrite history. Finalize whether history includes drafts and export before P4-B. Do not alter current global feature mapping to implement historical read access. Cancellation, credit notes, payments and approval are out of scope; `INVOICE_APPROVAL` is reserved for P9.

## Numbering

Prefer a transactional counter row per `(TenantId, NumberYear)`, with `INSERT … ON CONFLICT … DO UPDATE … RETURNING LastValue` and an explicit capacity check (or precreate then `UPDATE … RETURNING` with the same guard). PostgreSQL locks the counter row; another validation for the same tenant/year observes its latest committed value. A unique invoice index is the final safeguard. Check invoice state/version *before* allocating, and use a consistent lock order: verified tenant write lock, invoice/customer scope, then counter. Different tenants have different counters; same-tenant writes may contend, which is acceptable initially. Measure before replacing the simple strategy. Separate `SELECT … FOR UPDATE` followed by an update is valid but adds a round trip; PostgreSQL sequences advance even on rollback and complicate tenant/year provisioning; `MAX()+1` races without broader locking and is not recommended.

Illustrative format `FAC-2026-000001`: fixed prefix, year from the agreed invoice-date policy and six-digit annual counter, no rollover past the limit. Counters restart at one for a new tenant/year; changing a customer or feature state never resets them. Rollback undoes issuance if the counter and invoice are in the same transaction. This is **not** a claim of legally gapless numbering or fiscal compliance.

## Idempotency

Require a caller-generated high-entropy key for create and validation. Operation discriminates `invoice.create` from `invoice.validate`; a validation fingerprint includes route invoice ID and expected version. Hash a documented, versioned canonical form (stable property order, normalized decimal/date strings, meaningful line order, relevant nulls); exclude request/authentication metadata. Bind the record to the initiating actor, and revalidate session, tenant, current permission, applicable entitlement and target visibility before returning a replay. A different actor cannot use someone else's key to retrieve a result.

In a single PostgreSQL transaction, attempt to reserve the unique key, perform the financial mutation and audit, and persist the completed outcome. Another same-key request waits on uniqueness, then reads the committed record: same fingerprint replays the original status and safe response, different fingerprint returns `409`. Use a transaction pattern compatible with PostgreSQL visibility (e.g. read committed conflict handling followed by a new statement after the winner commits); do not return a success before commit. A rollback leaves no durable reservation; retryable failure can use the same key. After a network failure retry the same key, not a new key. Do not cache authorization denials or transient/server failures. Propose retaining successful records for 72 hours, with scoped expiry cleanup; create retries after expiry can duplicate a draft and must be disallowed by client policy or addressed by a longer retention decision. Validated state independently prevents re-numbering after expiry. PostgreSQL remains authoritative; no Redis.

## Decisions to approve before P4-B

- Approval of quantity, price and tax bounds/scales, line count, midpoint mode, line rounding vs. tax-bucket rounding, zero-priced invoices, and precise operator tax rules.
- Legal/business review of invoice date and year/time-zone policy, prefix, annual reset, overflow and treatment of backdating; no fiscal conclusion in this proposal.
- Required snapshot fields, retention, privacy, version strategy, and both application and database enforcement of validated-row immutability.
- Final permission matrix (including post-revocation historical read/export and draft treatment), replay contract, retention and after-expiry behavior.
- Whether inactive customer drafts are frozen entirely or may be corrected by choosing a different active customer; validate as a separate policy.
