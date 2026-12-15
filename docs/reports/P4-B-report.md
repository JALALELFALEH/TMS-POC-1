# P4-B verification report

**Final status: PASS for the isolated local POC.** The accepted build passed 37/37 unit tests, 59/59 invoice integration tests, and 113/113 post-change regression tests, with zero failures or skips. This is a technical acceptance result, not a production security or fiscal certification.

P4-B adds free-form MAD drafts and a single validation transition. It calculates and records line-rounded amounts on the backend, uses a tenant/year counter, saves an immutable billing snapshot on validation, and commits the financial mutation, audit, and replay receipt together. It was implemented and migrated in the dedicated P4-B test environment. The original local POC remains at its prior deployment.

## Checkpoint and workspace

- Authorized desktop checkout: `C:\Users\DELL\Desktop\TMS-PRO-POC-01`, branch `main`. P4-A checkpoint: `82d4f603a9b41d93d7e59c30dafd88660f66a1c8`, directly following the specified baseline `2969a4d1e5d1104ac8e10e11430d3a386971c8cf`. The checkpoint already existed on `main` and `origin/main`; no duplicate commit was created.
- Reviewed the 18-file P4-A commit, customer model, API, migration, report and financial proposal. No tracked secret, backup, private-key or test-result file was identified in the commit. The approved pre-existing indentation-only working-tree change in `backend/src/TmsPro.Modules/FeatureManagement/FeatureAvailability.cs` is preserved.
- The original P4-A report records a Host-header fixture error, PostgreSQL connection-limit errors (`53300`) in a concurrent run, and a stale pooled connection (`57P01`) after a planned database stop. Restarting only the affected test API and rerunning serially produced the accepted 28/28. The partner machine's original TRX files were unavailable in this checkout; the current preflight uses newly generated evidence.

## Preflight evidence

| Check | Result | Evidence |
|---|---|---|
| Original P0 endpoints | PASS | Liveness, readiness and `/api/v1/system/status` each returned `200` direct on `5180` and proxied on `5173`. |
| Environment and scope | PASS | Local `desktop-linux` named-pipe context, Linux Engine `29.8.2`, Compose `5.6.0`, pinned .NET SDK `10.0.405` and PostgreSQL `18.7`. The original stack was preserved. A separate project, `tms-pro-poc-01-p4b`, has its own internal database network and named volume. |
| Backup and isolated restoration | PASS | `.git/p4b/before-p4b.dump`, SHA-256 `78F12EDD119FB2A7AED22FB1649A39E8403436A7C3BE42D6783AD2E46A5AB5C8`. `pg_restore --exit-on-error --single-transaction` into `tmspro_poc01_p4b_restore` matched two tenants, five users, four features, seven forced-RLS tables, and the P2/P3 identity migration IDs. |
| Baseline PostgreSQL privileges | PASS | Both application DB roles lack superuser and `BYPASSRLS`. Runtime owns no application relations and cannot create in the application schema, delete entitlement rows, or update audit. The verified DB container has no published ports. |
| Baseline builds | PASS | Pinned API Docker build and four stable integration projects built successfully. Frontend lint and production build passed with Node `22.23.5` and npm `10.9.9`. |

The [financial calculation specification](../architecture/financial-calculations.md) reconciles the approved P4-B rules with the P4-A proposal. Independent decimal checks matched the six supplied vectors and confirmed the storage bound; they are not counted as unit tests.

The first preflight run passed MT 20/20, AU 32/32, and FM 33/33. The customer run finished at 19/28 with nine `53300` connection-slot failures (CL02, CL09, CL16, CL17, CL18, CL22, CL24, CL26, CL27). Although the suites ran serially, the earlier fixture APIs still held connections in their pools. The customer rerun isolates its API from those pools. The original run is retained as `p4a.trx`.

The complete customer rerun passed 28/28 after stopping the other P4-B fixture APIs and restarting the customer fixture API. No PostgreSQL limit or application code changed. The accepted `p1.trx`, `p2.trx`, `p3.trx`, and `p4a-rerun.trx` under `.git/p4b/preflight-results` contain all 113 unique expected test IDs, each passing with no skips.

## Implementation and unit verification

- `backend/src/TmsPro.Modules/Invoicing/` contains the invoice model and exact, HTTP-independent decimal calculations.
- `backend/src/TmsPro.Api/Invoices/` contains the five invoice endpoints, transactional operations, and strict JSON request and response shapes. The existing application pipeline supplies the authenticated account, tenant, permission checks, antiforgery, Problem Details, and audit infrastructure.
- `backend/src/TmsPro.Infrastructure/Invoices/` and migration `20261214190241_InvoiceEngine` map the four tenant tables, grant the runtime role only required rights, install forced RLS and immutability constraints, and seed four permissions. The migrated `INVOICING` definition is implemented; only the mutation permissions map to it. The separate historical read permission has no mutation entitlement dependency.
- The migration succeeded explicitly as `tmspro_poc_migration` on `tmspro_poc01_p4b_test`. The existing optional GSS-library diagnostic appeared; PostgreSQL SCRAM authentication succeeded. The pinned Docker source build later timed out during package restore. The compiled application was published with the pinned local SDK and packaged with the pinned ASP.NET runtime for isolated verification.
- `TmsPro.Invoicing.UnitTests`: **37 passed, 0 failed, 0 skipped** in the pinned Linux SDK runner (`.git/p4b/invoice-results/unit-final.trx`). Coverage includes the six approved vectors, line-level rounding, mixed rates, maximum amounts/line count, rejection before overflow, invariant precision, and JSON contract rejection of client totals.

EF reports no pending model changes after the migration. Inspection confirmed all four invoice tables have enabled and forced RLS, are owned by `tmspro_poc_migration`, and `INVOICING` is mapped only to `invoices.create`, `invoices.update`, and `invoices.validate`.

The first invoice-suite invocation stopped at compilation because two fixture variables shared a switch-block scope. The next invocation compiled (one transient shared build-cache file warning) but stopped before running xUnit because the PowerShell fixture treated a feature-list response as a single row and did not enable `INVOICING`. The attempted draft returned `403` as expected for an ungranted entitlement. The script was corrected to select and validate the single feature entry explicitly.

The first executed invoice suite passed 58/59. IV44 failed with HTTP `500` during concurrent two-tenant reads. The API log for that test window showed Npgsql timeouts. An overlapping post-change regression run passed MT 20/20 and AU 30/32; AU23 encountered HTTP `500` during concurrent reads and AU21 exceeded its existing HTTP timeout during rate-limit checks. The regression API logged Npgsql connect/read timeouts. A serial rerun still passed 58/59 with IV44 returning `500` during concurrent reads. The earlier TRX files are preserved. The application pool was then bounded to 12 connections per API process and application connect/command timeouts adjusted from two to five seconds. Readiness keeps its independent two-second query deadline and three-second outer registration timeout. These settings do not retry a financial operation. The concurrent test requests, client timeouts, grants, and test assertions were left intact.

After the pool change, all 59 invoice scenarios passed, including IV44. The next P2 attempt passed 31/32. AU23 still failed, this time with pool-exhaustion errors at `TenantOperation.BeginTransactionAsync`: each legacy isolation request held an access database transaction while opening a second database transaction for the same tenant. The authenticated diagnostic routes now enlist the P1 records context in the existing authorized, tenant-scoped transaction. They retain the same tenant filter and RLS policy; the outer transaction owns commit and rollback. The independent P1 transaction path and P3 configurable-action route are unchanged. The final build passed AU23 and IV44 with their original concurrency.

## Invoice integration cases

These are the accepted results on the final API build, verified by individual test ID in `.git/p4b/invoice-results/iv.trx`. IV01–IV50 are mandatory; IV51–IV59 add boundary and authorization coverage.

| ID | Result | Check |
|---|---|---|
| IV01 | PASS | Authorized draft creation persists the header, line, and audit record. |
| IV02 | PASS | Free-form creation succeeds without any transport document. |
| IV03 | PASS | Missing or nonexistent customer is rejected without persistence. |
| IV04 | PASS | Inactive customer is rejected on creation. |
| IV05 | PASS | Cross-tenant customer ID is rejected without persistence in either tenant. |
| IV06 | PASS | Negative or zero quantity, negative price, and out-of-range tax are rejected. |
| IV07 | PASS | Excess precision, excessive values or line count, and unsupported currency are rejected. |
| IV08 | PASS | Approved rounded totals match stored line amounts. |
| IV09 | PASS | Supplied header and line amounts cannot alter authoritative amounts. |
| IV10 | PASS | Draft changes recalculate and persist totals and increment the version. |
| IV11 | PASS | Stale draft update returns `409` and preserves the stored result. |
| IV12 | PASS | Validation persists the final invoice data, actor, and number in the success audit event. |
| IV13 | PASS | An unvalidated draft has no final number. |
| IV14 | PASS | Independent tenant counters can issue the same formatted number. |
| IV15 | PASS | Concurrent validations of different invoices allocate distinct numbers. |
| IV16 | PASS | Concurrent validation of one invoice produces one success, one conflict, and one counter increment. |
| IV17 | PASS | A concurrent update and validation result in one coherent version. |
| IV18 | PASS | The API rejects editing a validated header and exposes no delete operation. |
| IV19 | PASS | Runtime SQL cannot add, update, or delete a line on a validated invoice. |
| IV20 | PASS | Runtime SQL cannot rewrite the finalized header, change its status, or delete it. |
| IV21 | PASS | The customer snapshot contains the approved fields and cannot be rewritten. |
| IV22 | PASS | Live customer updates or deactivation do not change the snapshot. |
| IV23 | PASS | Deactivation before validation prevents allocation and leaves the draft unchanged. |
| IV24 | PASS | Concurrent deactivation and validation have a consistent serialized outcome. |
| IV25 | PASS | Same-key creation with equivalent decimal spellings returns the original result. |
| IV26 | PASS | Same creation key with different inputs returns `409`. |
| IV27 | PASS | Concurrent duplicate creation commits one draft and one audit entry. |
| IV28 | PASS | Concurrent duplicate validation returns one committed number and success event. |
| IV29 | PASS | Validation replay does not increment the counter or duplicate the audit event. |
| IV30 | PASS | Discarding the original response and retrying after commit returns the original invoice. |
| IV31 | PASS | Revoked entitlement or missing RBAC blocks replay. |
| IV32 | PASS | Forced failure after allocation rolls back the invoice, counter, audit and receipt. |
| IV33 | PASS | Forced audit failure rolls back the financial transaction. |
| IV34 | PASS | Forced receipt-persistence failure rolls back the financial transaction. |
| IV35 | PASS | Missing invoice permission returns `403` and does not create an invoice. |
| IV36 | PASS | Invoice permission without entitlement cannot authorize a mutation. |
| IV37 | PASS | Revocation denies subsequent writes in the same authenticated session. |
| IV38 | PASS | An authorized member can consult retained invoices after revocation. |
| IV39 | PASS | Historical reads without `invoices.read` return `403`. |
| IV40 | PASS | A tenant cannot read the other tenant's invoice. |
| IV41 | PASS | Cross-tenant update leaves the other tenant's invoice unchanged. |
| IV42 | PASS | A cross-tenant line relationship fails its composite FK. |
| IV43 | PASS | Forced RLS hides the other tenant's rows even when EF filters are ignored. |
| IV44 | PASS | Concurrent tenant HTTP reads returned only the correct tenant's invoice; foreign IDs returned `404`. |
| IV45 | PASS | A reused PostgreSQL connection does not retain prior tenant scope. |
| IV46 | PASS | An unscoped platform actor cannot consult or mutate invoices. |
| IV47 | PASS | Customer/status/number/date filtering and bounded pages are correct. |
| IV48 | PASS | A real API restart preserves the committed invoice, counter, and usable session. |
| IV49 | PASS | A real PostgreSQL stop interrupts validation after allocation; state rolls back, and a same-key retry after recovery commits once. |
| IV50 | PASS | Runtime lacks ownership, bypass, trigger-disabling, truncation and audit-edit privileges. |
| IV51 | PASS | Separate years have independent counters. |
| IV52 | PASS | Counter exhaustion returns `409` and preserves the draft. |
| IV53 | PASS | Invalid dates are rejected and 100 maximum lines fit storage and validate. |
| IV54 | PASS | Database checks reject inconsistent totals, invalid lifecycle fields, and noncontiguous line positions. |
| IV55 | PASS | Tenant RBAC cannot delegate a commercially unavailable invoice mutation. |
| IV56 | PASS | Missing feature mapping fails closed for execution and delegation. |
| IV57 | PASS | Historical read denies inactive tenant scope and works again after reactivation. |
| IV58 | PASS | Missing antiforgery or malformed/missing idempotency key leaves no invoice. |
| IV59 | PASS | Reusing a validation key for a different invoice returns `409`. |

## Outage and recovery

The test script held the finalizing `UPDATE` in an isolated test trigger after the counter upsert and confirmed the runtime connection was waiting inside that trigger. Stopping only `tms-pro-poc-01-p4b-postgres-1` caused the pending HTTP validation to return `500`. While PostgreSQL was stopped, liveness and system status returned `200` and readiness returned sanitized `503`. After restart, the PostgreSQL system identifier and named volume were unchanged. The script waited for readiness, removed the test trigger, and restarted only the isolated invoice API to retire its pooled connections. IV49 then verified the original draft, counter, and absence of committed validation audit/receipt. A same-key retry committed once and replay did not allocate again. The original POC's direct and proxied endpoint checks still returned `200`.

## Post-change baseline regression

The four suites ran serially against the final image in the isolated regression project. Each required test ID was verified in the accepted `.git/p4b/regression-results/` TRX files. These are post-change results; the preflight repeat is not counted again.

| Suite | IDs | Passed | Failed | Skipped |
|---|---|---:|---:|---:|
| P1 tenancy | MT01–MT20 | 20 | 0 | 0 |
| P2 access | AU01–AU32 | 32 | 0 | 0 |
| P3 commercial control | FM01–FM33 | 33 | 0 | 0 |
| P4-A customers | CL01–CL28 | 28 | 0 | 0 |
| **Total** | | **113** | **0** | **0** |

## Contract and scope

See [invoicing](../architecture/invoicing.md) for the REST contracts, schema, customer snapshot, lifecycle, audit, transaction and historical access policies; [financial calculations](../architecture/financial-calculations.md) for the formulas, precision, bounds, and test vectors; [invoice numbering](../architecture/invoice-numbering.md) for the annual sequence; and [financial idempotency](../architecture/financial-idempotency.md) for the replay rules. See the [decision record](../decisions/ADR-invoice-engine.md) and [operations guide](../architecture/p4b-operations.md) for tradeoffs and reproducibility.

The isolated API OpenAPI document exposes all five invoice operations. Its input schema gives separate string patterns and bounds for quantity, unit price and tax rate. The invoice API rejects client totals and accepts no transport document identifiers. Frontend lint and production build passed after implementation, with no frontend changes.

The accepted image `tms-pro-poc-01-api:p4b-test` has manifest digest `sha256:f32d024d4b89230a9e0579549ea8cc89dd7e97199d0fb360fbbe33db38c6d4ce`. The isolated invoice API is running at `http://127.0.0.1:5480`, with live/ready/system status `200`; its PostgreSQL container is healthy with no host port bindings. The original `5180` API and `5173` proxy also returned `200` for all three P0 endpoints. The original deployments and named volumes were preserved; only owned test services were stopped, restarted, or replaced during testing. No volumes were removed or pruned.

## Git and deliverables

`main` remains at the existing P4-A checkpoint, tracking `origin/main`. The reviewed P4-B changes are unstaged and uncommitted. No pull, merge, rebase, reset, stash or push took place after authorized preflight started. A scan of all changed paths and content found no local credential values, backup or TRX files, private keys, or build outputs in the proposed source changes. The two new test lock files are reproducible dependency metadata.

| Changed paths | Purpose |
|---|---|
| `backend/src/TmsPro.Modules/Invoicing/{Invoice,InvoiceCalculator}.cs` | Domain model and calculation engine |
| `backend/src/TmsPro.Modules/FeatureManagement/FeatureAvailability.cs` | Explicit fail-closed delegation for invoice mutations; preserves the pre-existing indentation change |
| `backend/src/TmsPro.Api/Invoices/{InvoiceContracts,InvoiceEndpoints,InvoiceOperations}.cs` | REST, validation, persistence orchestration, snapshots, idempotency and numbering |
| `backend/src/TmsPro.Api/{Access/AccessRequests.cs,Access/TenantAdminEndpoints.cs,Program.cs,TmsPro.Api.csproj}` | Audit metadata, shared transaction for the diagnostic routes, route registration, isolated target and test visibility |
| `backend/src/TmsPro.Infrastructure/Invoices/{InvoiceModel,InvoiceSql}.cs` | Persistence mapping and database enforcement |
| `backend/src/TmsPro.Infrastructure/Access/{AccessDb,AccessPermissions}.cs`, `Access/Migrations/*InvoiceEngine*.cs`, `Access/Migrations/AccessDbModelSnapshot.cs` | EF context, permissions and migration |
| `backend/src/TmsPro.Infrastructure/PostgresRegistration.cs` | Bound per-process connections and tune application timeouts while preserving the separate readiness deadline |
| `backend/src/TmsPro.Infrastructure/TmsPro.Infrastructure.csproj`, `backend/tools/TmsPro.Migrator/Program.cs` | Integration test access and explicit isolated migration target |
| `backend/tests/TmsPro.Invoicing.UnitTests/`, `backend/tests/TmsPro.Invoicing.IntegrationTests/` | Test suites, project files and package locks |
| `docs/architecture/{invoicing,financial-calculations,invoice-numbering,financial-idempotency,p4b-operations}.md`, `docs/decisions/ADR-invoice-engine.md`, this report | Decisions, contracts, operations and evidence |

## Limitations and deviations

The provisional date range is 2000–2099. Annual numbering, decimal rounding and tax amounts are POC rules; legal numbering, tax exemptions/rates, reporting, accounting integration and fiscal record retention require separate review. The initial deployment assumes two companies. The 100-company and 400,000-invoice-per-month figures remain hypotheses and were not benchmarked. Same-tenant writes serialize and receipts are retained without automated cleanup; assess contention and production retention separately. P4-C, P5, and the other excluded financial and frontend capabilities were not started.
