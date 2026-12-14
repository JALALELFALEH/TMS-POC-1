# P4-A validation report

**Status: PASS for the local POC.** All 28 customer tests passed in the final serial run; all 85 existing integration tests passed before and after the change, with zero failures or skips in the accepted runs. P4-A implements customer management and a written financial architecture proposal. No invoices, payments, financial numbers, transport integration or customer UI were implemented.

## Workspace, baseline and recovery

- Workspace: `C:\TMS-ERP\TMS-POC-1`, `main`, HEAD `2969a4d1e5d1104ac8e10e11430d3a386971c8cf`. Preflight was clean; its parent application baseline is `dc6243f`. The P0–P3 and P3-R reports, tenancy/access decisions, feature delegation, EF scope, database grants and Compose isolation were reviewed.
- `git bundle verify` passed on the full `main` bundle staged outside the repository. Bundle SHA-256: `052CB776ADDF8049FBA0DAA78045DB98A067AB605C586140871FF6EF99514703`. No branch switch, reset, commit or push was used.
- Preflight P0 direct and proxied liveness, readiness and system status each returned `200`. The 85 existing integration tests passed before any repository edits in a separate project, not against the running P3-R fixture database.
- Backed up the authorized P3-R project's `tmspro_poc01` through its exact PostgreSQL container. SHA-256: `EDA2ACAB4633A01CB0153CA035243A2DE02636A475390A95BE9AE104D623A06E`. A `pg_restore --exit-on-error --single-transaction` into a new `tmspro_poc01_p4a_restore` in the separate preflight project matched two tenants, five users, four features, 11 audit rows, both identity migration IDs and seven forced-RLS tables. The archive and fresh fixture credentials remain outside Git.
- Local context `desktop-linux`, Engine `29.8.2` (Linux), Compose `5.6.0`, pinned PostgreSQL `18.7` and SDK `10.0.405`. Preflight project `tms-pro-poc-01-p4a-2969a4d`; post-change project `tms-pro-poc-01-p4a-post-2969a4d`. Each has its own network, private PostgreSQL, volumes and independent fictional fixture secrets. The earlier P3-R stack and unrelated services were not changed. No PostgreSQL port was published.

## What changed

| Paths | Purpose |
|---|---|
| `backend/src/TmsPro.Modules/Customers/Customer.cs`, `backend/src/TmsPro.Infrastructure/Customers/CustomerModel.cs` | Customer entity, field limits, tenant key, relationship and persistence mapping. |
| `backend/src/TmsPro.Api/Customers/CustomerEndpoints.cs`, `backend/src/TmsPro.Api/Program.cs` | Six customer REST operations, validation, authorization, optimistic concurrency, audit and OpenAPI. Development allows the dedicated P4-A test database. |
| `backend/src/TmsPro.Infrastructure/Access/AccessDb.cs`, `AccessPermissions.cs`, `Access/Migrations/*CustomerManagement*.cs` and `AccessDbModelSnapshot.cs` | Tenant-filtered EF, five permissions, versioned migration, restricted grants, forced RLS and snapshot. |
| `backend/src/TmsPro.Infrastructure/TmsPro.Infrastructure.csproj`, `backend/tools/TmsPro.Migrator/Program.cs`, `backend/tests/TmsPro.Customers.IntegrationTests/` | Isolated migration target; standalone xUnit HTTP/PostgreSQL suite and its lockfile with the same dependency versions. |
| `docs/architecture/customer-management.md`, `docs/architecture/financial-model-proposal.md`, `docs/decisions/ADR-customer-management.md`, this report | Architecture, operations, pending financial design decisions and evidence. |

New migration `20261214165316_CustomerManagement` was applied with the migration identity in the P4-A test stack, including a verified upgrade from an already migrated P3 database. It created `tmspro.clients` with a composite `(TenantId, Id)` key, restrictive tenant FK, tenant reference uniqueness, length/check constraints and tenant-prefixed indexes. Forced RLS uses both `USING` and `WITH CHECK`; tests checked five `clients.*` permissions, no mapping to commercial features and no remaining temporary migration policies. Runtime cannot change ownership, ID or creation time, delete, truncate, own the schema or bypass RLS. Successful customer mutations and PII-free audit entries share the access transaction. The API did not receive migration credentials.

OpenAPI returned all six operations: `GET` and `POST /api/v1/clients`, `GET` and `PATCH /api/v1/clients/{id}`, and `POST` to that ID’s `/activate` and `/deactivate`. List operations paginate deterministically, search by reference/company name, filter by active state and allow only documented sorting. Tenant-hidden IDs use the same `404` as missing IDs. Customer permissions do not grant or depend on invoicing.

## Verification

| Check | Before changes | After changes |
|---|---|---|
| P1 `MT01`–`MT20` | 20/20 | 20/20 |
| P2 `AU01`–`AU32` | 32/32 | 32/32 |
| P3 `FM01`–`FM33` | 33/33 | 33/33 |
| Existing integration totals | **85 passed, 0 failed, 0 skipped** | **85 passed, 0 failed, 0 skipped** |
| P0 and OpenAPI | Direct and proxied health/status `200` | PASS. Direct API `5380` and Vite `5373` returned `200` for liveness, readiness and status. DB-only outage left liveness/status at `200` and readiness at sanitized `503` on both paths. API-only outage returned proxy `502` with PostgreSQL healthy. Recovery and full stop/start restored all `200` responses and preserved the PostgreSQL system identifier and named volume. All six customer OpenAPI operations verified. |
| Backend | Baseline Docker build | Locked restore/build of solution and customer suite: 0 warnings and errors. Pinned Docker build passed. |
| Frontend | Existing P3-R baseline | `npm ci`, lint and production build passed using Node `22.23.5` / npm `10.9.9`; no frontend code changed. |

The Linux SDK runner used real PostgreSQL, cookies and HTTP. Artifacts stay outside Git under the P4-A staging `results` directories. The initial customer run hit the existing Host allowlist; the runner was corrected to use the same permitted Host header as the existing suites. A concurrent run with the existing suites reached PostgreSQL's connection limit (`53300`) in CL02, CL24 and CL27; the other 25 cases passed. The first P0 recovery probe ran before the restarted API accepted HTTP; a bounded readiness wait resolved this without changing the API. The next customer run, started immediately after the planned outage, returned a transient login `500` in CL15 (`57P01`, a connection terminated during database shutdown) on the separate CL fixture API that was not restarted with the P0 API. The other 27 cases passed. The final serial run restarted only that test fixture to retire stale pool connections and passed all cases. No limits, security checks or grants were changed.

### Customer integration results: 28 passed, 0 failed, 0 skipped

Final result: `cl-0c2a8e0a8f3c4cafba669b19488f090d.trx`, database `tmspro_poc01_p4a_test`.
The accepted customer run and both existing regression runs were checked against their TRX test IDs, not just their totals.

| ID | Result | Verified |
|---|---|---|
| CL01 | PASS | Authorized create persisted with normalized reference, tenant and version. |
| CL02 | PASS | Anonymous create returned `401`; no row persisted. |
| CL03 | PASS | Non-creator returned `403`; no row persisted. |
| CL04 | PASS | Detail returned the correct record in its tenant. |
| CL05 | PASS | Cross-tenant detail returned `404`. |
| CL06 | PASS | Cross-tenant PATCH returned `404`; stored name and version unchanged. |
| CL07 | PASS | Supplied tenant ID rejected; no row in either tenant. |
| CL08 | PASS | HTTP and runtime SQL could not change ownership. |
| CL09 | PASS | Canonically duplicate reference in one tenant returned `409`. |
| CL10 | PASS | Identical references persisted separately in two tenants. |
| CL11 | PASS | Invalid data rejected without persistence. |
| CL12 | PASS | Case-insensitive tenant-scoped reference/name search and literal wildcard handling. |
| CL13 | PASS | Deterministic pages, tie-breaking, and `hasMore`. |
| CL14 | PASS | Oversize page and invalid page/sort rejected. |
| CL15 | PASS | Inactive row and reference preserved, historically readable and correctly filtered. |
| CL16 | PASS | Reactivation persisted and incremented the version. |
| CL17 | PASS | Concurrent writes produced one `200`, one `409`, and one version increment. |
| CL18 | PASS | Forced RLS blocked foreign rows with EF filters ignored; EF filter also failed closed before scope. |
| CL19 | PASS | Scoped raw SQL hid foreign rows, blocked foreign update/insert, and left stored data unchanged. |
| CL20 | PASS | Forty concurrent HTTP operations across A/B did not leak records. |
| CL21 | PASS | One physical pooled connection retained no tenant scope between transactions. |
| CL22 | PASS | Unscoped platform administrator had no customer read/write access. |
| CL23 | PASS | An active session lost access immediately after permission revocation. |
| CL24 | PASS | All four mutation audit actions had actor/tenant/target/correlation with no copied customer values. |
| CL25 | PASS | Deferred audit trigger failed at commit; neither customer change nor audit entry persisted. |
| CL26 | PASS | Runtime had no ownership, bypass, DDL, delete, truncate or audit mutation rights. |
| CL27 | PASS | Limited actor could delegate held `clients.read` but not `clients.create`; stored grants verified. |
| CL28 | PASS | P0 status, authenticated access, feature discovery and existing tenant diagnostics remained operational. |

## Financial design and decisions

[Financial model proposal](../architecture/financial-model-proposal.md) covers free-form Draft/Validated invoices, customer snapshots, tenant-aware keys, exact `decimal`/`NUMERIC` arithmetic, MAD, line-level midpoint-away-from-zero rounding, amount bounds, a transactional annual counter, PostgreSQL idempotency, and the proposed separation of historical reads from entitlement-controlled mutations. Ordinary, fractional, mixed-tax, zero-tax, zero-price, midpoint, invalid-input, maximum and overflow vectors are specified. The valid arithmetic and amount-overflow boundaries were checked independently with .NET decimal arithmetic; no financial runtime was implemented.

Before P4-B, approve amounts/scales and rounding and their fiscal implications, invoice date/year and numbering rules, snapshot/retention and immutability enforcement, permission and history/export policy, treatment of inactive customers on existing drafts, and the idempotency/replay contract. The proposed historical read policy was not applied to current feature-management rules.

## Limitations and deviations

- This is not a production security or fiscal sign-off. No large-scale performance validation, production TLS/key management, or new rate-limit architecture was attempted. Customer search has bounded responses but is not benchmarked. Neither the 100-company nor the 400,000-invoice-per-month hypothesis was exercised.
- API health recovery does not guarantee that the first authenticated request on every surviving process succeeds after a PostgreSQL restart. No automatic retry was introduced for authenticated writes; validate connection recovery and retry policy before production.
- Windows Application Control blocked native EF migration scaffolding. The migration was generated with EF `10.0.16` in the pinned Linux SDK container, not by altering Windows security. Linux runtime emitted the existing optional GSS-library warning during migrations; local SCRAM connections succeeded.
- P4-A was not deployed over the earlier P3-R stack. Migrations, outages and tests were restricted to the new isolated projects. No volumes were reset or pruned. No stage/commit/push, P4-B, P4-C, or changes to dependencies or the frontend were made.

No P4-A acceptance blocker remains. The original P3-R POC and the P4-A validation environment were left operational. The post-change POC uses API `http://127.0.0.1:5380` and its status proxy `http://127.0.0.1:5373/#/status`. Git shows six modified tracked files and twelve new files, with an empty index and no credential or runtime artifacts among the changes. The phase remains uncommitted on `main`; no further implementation is authorized by this report.
