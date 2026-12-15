# P5-A — Manual payment engine

**Final status: PASS for the isolated local POC.** The accepted runs passed 313/313 cases with zero failures or skips: 37 existing and 18 payment unit tests, 172 existing and 58 payment integration tests, and 28 browser scenarios. Preflight and supplemental repetitions are excluded. The backend supports manual MAD postings for one validated invoice, independent settlement summaries, and immutable history. P5-A adds no payment frontend or external money movement.

## Baseline protection

- Authorized checkout: `C:\Users\DELL\Desktop\TMS-PRO-POC-01`, branch `main`. At intake Git was clean and matched `origin/main` at `d2e8c13821423bcca6e730459b4104201240b633`. P4-C had already been committed and pushed after its report, contrary to the brief's working-tree assumption. Its parent was `4ea8823d6cd3f93860cb28a168b3764a08fd9fb8`.
- The requested local checkpoint `df4613871cab8147da8afd13522bc90bc74d480a` (`feat: integrate customer and invoice workflows into React`) has the same tree as `d2e8c13`. This empty marker avoids rewriting published history. No push.
- Reviewed the 17 P4-C paths, acceptance report, integration and operations documentation, six accepted TRX files, 28 browser results, P0 log, and five separate IV44 passes. The proxy filters cookie namespaces. Tenant-keyed views and scope checks protect switches, BigInt-backed validation preserves decimal strings, and uncertain financial submissions retain scoped keys for explicit replay. The review found no out-of-scope artifacts, browser state, local credential values, or private keys. The prior lint and UI03 failures and their fixes remain in the [P4-C report](P4-C-report.md).
- All three health probes initially returned `200` on `5173`, `5180`, `5480`, `5481`, and `5490`. The original, P4-B, and P4-C projects and volumes were preserved.
- Dedicated Compose project `tms-pro-poc-01-p5a`, private network `tms-pro-poc-01-p5a_database`, database `tmspro_poc01_p5a_test`, and API `http://127.0.0.1:5581/`. No database port binding. Temporary regression ports: `5580`, `5582`, and `5591`. The restored fixture had two active companies and two inactive browser fixtures.
- Local P4-C `pg_dump -Fc` archive `.git/p5a/before.dump`, SHA-256 `F8D61BC64168DF5DA8F0165083F03D33F11D69409B0858799EC695B1B62A92CC`. Single-transaction restore with exit on error matched 4 tenants, 7 users, 12 invoices, 14 lines, 35 customers, 4 features, 4 identity migrations, and 12 forced-RLS tables. Ordered contents of invoices, lines, and invoice receipts matched (`.git/p5a/restore-digests.txt`). The verification used separate copies for invoice, browser, and earlier regression fixtures.

## Changes and contracts

| Files under `backend/` | Responsibility |
|---|---|
| `src/TmsPro.Modules/Payments/Payment.cs`, `FeatureManagement/FeatureAvailability.cs` | Immutable posting, exact amount validation, derived status, and commercial delegation |
| `src/TmsPro.Infrastructure/Payments/{PaymentModel,PaymentSql}.cs` | EF model, forced RLS, restricted posting function, and evidence and immutability triggers |
| `src/TmsPro.Infrastructure/Access/{AccessDb,AccessPermissions}.cs`, `Access/Migrations/20261215075045_PaymentEngine*.cs`, `Access/Migrations/AccessDbModelSnapshot.cs`, `TmsPro.Infrastructure.csproj` | Tenant filters, permission registration, migration, and integration-test access |
| `src/TmsPro.Api/Payments/{PaymentEndpoints,PaymentOperations}.cs`, `Access/AccessRequests.cs`, `Program.cs`, `tools/TmsPro.Migrator/Program.cs` | HTTP contracts, shared tenant lock, application composition, and isolated Development target |
| `tests/TmsPro.Payments.UnitTests/`, `tests/TmsPro.Payments.IntegrationTests/` | Two locked xUnit projects, real HTTP and database fixtures, and restart/outage orchestration |

See the [decision](../decisions/ADR-payment-engine.md), [API and schema](../architecture/payments.md), [concurrency](../architecture/payment-concurrency.md), [idempotency](../architecture/payment-idempotency.md), and [operations](../architecture/p5a-operations.md).

The Development OpenAPI document exposed `GET /api/v1/payments`, `GET /api/v1/payments/{id}`, `GET` and `POST /api/v1/invoices/{id}/payments`, and `GET /api/v1/invoices/{id}/payment-summary`. There are no payment update or delete operations.

`20261215075045_PaymentEngine` ran explicitly as the migration identity. EF reported no pending changes. Database inspection confirmed both new tables have enabled and forced RLS under `tmspro_poc_migration`. Runtime has `SELECT` on payments, `SELECT, INSERT` on receipts, and execution of the guarded posting routine. The POC assumes trusted application-controlled transaction settings. Neither the migration nor runtime login has superuser or RLS bypass privileges.

The API sums committed payments and subtracts them from invoice TTC. A positive remainder is `Unpaid` without postings or `PartiallyPaid` otherwise. Zero remainder is `Paid`, including zero TTC. Drafts have no payable status. C# decimal and `numeric(19,2)` cover the invoice ceiling `199999999780000.00`. No mutable balance or alteration to the invoice lifecycle is required.

## Baseline, build, and regression evidence

Both preflight and regression runs used real isolated PostgreSQL for HTTP integration and browser tests. The accepted image served preflight. The payment-enabled image served post-change checks. The existing test assemblies and concurrency were preserved. Only fixture addresses, container names, and evidence paths changed for the browser copy. The suites ran serially, stopping unused APIs before the customer suite. Results are under `.git/p5a/pre/` and `.git/p5a/post/`.

| Suite | Preflight | Post-change |
|---|---:|---:|
| Financial unit | 37/37 | 37/37 |
| Tenancy MT | 20/20 | 20/20 |
| Access AU | 32/32 | 32/32 |
| Features FM | 33/33 | 33/33 |
| Customers CL | 28/28 | 28/28 |
| Invoices IV | 59/59 | 59/59 |
| Playwright UI01–UI28 | 28/28 | 28/28 |
| **Total** | **237/237** | **237/237** |

The integration IDs and browser IDs were verified individually. The five historical IV44 repetitions are excluded. Both invoice runs interrupted validation with HTTP `500`, verified `200/503/200` liveness/readiness/status, restored the same database and volume, and restarted the fixture API before the invoice recovery suite.

The locked solution restore used the local package cache. Release build passed with zero warnings and errors. The pinned .NET SDK `10.0.405` published the app for the pinned ASP.NET `10.0.16` non-root runtime, using the offline packaging procedure rather than a network-dependent Docker restore. Both new test projects built in locked mode. An isolated unmodified frontend copy passed `npm ci`, strict lint, TypeScript, and Vite production build. No frontend file changed.

Payment unit tests: **18/18**, no failed or skipped cases (`.git/p5a/pu.trx`). Coverage includes exact addition, multiple installments, final settlement, status boundaries, zero TTC, ceiling and overflow, invalid precision, nonpositive inputs, currency, and negative balance prevention.

## Payment integration checks

**PY01–PY58: all 58 IDs individually verified PASS**, zero failed or skipped (`.git/p5a/payment-second/py.trx`). This includes all 50 mandatory cases and eight additional checks. The tests use xUnit, cookie-authenticated HTTP, antiforgery tokens, and real PostgreSQL. `Stored` compares the posting count and sum, linked receipt count, and successful audit count for each target. Each row below passed.

| ID | Assertion |
|---|---|
| PY01 | Unpaid to paid, full MAD 10,000 and audit identity, amount, time, and correlation |
| PY02 | Permitted 0.10 installment leaves 9999.90 |
| PY03 | Two installments total 0.30 exactly |
| PY04 | Final 9999.70 settles the invoice |
| PY05 | 2000.01 against 2000 outstanding conflicts |
| PY06 | Zero rejected |
| PY07 | Negative rejected |
| PY08 | Third fractional digit rejected |
| PY09 | EUR rejected |
| PY10 | Draft posting and payable summary conflict |
| PY11 | Missing invoice returns 404 |
| PY12 | Tenant B cannot post to A's invoice |
| PY13 | Further payment after settlement conflicts |
| PY14 | Zero TTC settled without posting; positive payment conflicts |
| PY15 | Two users attempt 1500 each against 2000 remaining: one 201 and one 409, total 9500 |
| PY16 | Concurrent 1000 + 1000 settle 2000 remaining |
| PY17 | Two independent invoices settle concurrently |
| PY18 | Equivalent amount spelling returns original response |
| PY19 | Changed amount or target with same key returns 409 |
| PY20 | Concurrent duplicate returns identical responses and one posting |
| PY21 | Discard response after headers, confirm commit in SQL, recover original ID |
| PY22 | Revoke role rights, deny replay and history |
| PY23 | Audit insert fault rolls back all three writes |
| PY24 | Receipt insert fault rolls back all three writes |
| PY25 | Post-insert trigger fault rolls back; same key succeeds after removal |
| PY26 | Missing create permission denies posting |
| PY27 | Disabled PAYMENTS denies full payment |
| PY28 | Disabled PARTIAL_PAYMENTS denies installment |
| PY29 | After earlier partial and revocation, only exact remainder succeeds |
| PY30 | Disabled INVOICING blocks dependent payment |
| PY31 | Same-session revocation denies new write and replay |
| PY32 | Historical list, payment detail, and summary survive revocation |
| PY33 | Invoice reader cannot access payments or summary; invoice detail excludes balance |
| PY34 | Unscoped platform administrator denied |
| PY35 | Foreign detail, list, and summary hidden |
| PY36 | Ignored EF filters still subject to RLS |
| PY37 | Single-connection pool alternates tenants and no scope without leakage |
| PY38 | Concurrent cross-tenant reads and writes with same key scoped separately |
| PY39 | Runtime foreign target rejected; direct composite FK violation 23503 |
| PY40 | Runtime update denied and owner update blocked by trigger |
| PY41 | Runtime delete denied and owner delete blocked by trigger |
| PY42 | Guarded SQL rejects 2001 against 2000 remaining; raw insert denied |
| PY43 | Identical full invoice detail before and after payment; lifecycle still Validated |
| PY44 | Pagination, inclusive dates, method, order, and page bounds |
| PY45 | Summary 345.68 paid, 9654.32 outstanding matches SQL |
| PY46 | API restart preserves posting, receipt, and balance |
| PY47 | PostgreSQL interruption after insertion leaves no committed posting, receipt, or success audit |
| PY48 | Second interrupted invoice recovers with original key, replay returns same UUID |
| PY49 | Missing CSRF, missing key, short key, and oversized key rejected |
| PY50 | Runtime ownership, RLS, role, schema, trigger, truncate, and receipt rights |
| PY51 | Date boundaries, malformed calendar date, and pre-invoice date |
| PY52 | Revoked membership blocks history and replay |
| PY53 | Disabled company blocks reads and writes |
| PY54 | Delegation outside commercial grant denied |
| PY55 | Partial replay still requires partial entitlement |
| PY56 | SQL rejects excess precision, zero, method, currency, and missing evidence |
| PY57 | Direct invoice total mutation and line deletion blocked after payment |
| PY58 | Method whitelist, text limits, numeric JSON, and client-supplied balance |

## Financial integrity and outage results

The shared tenant lock excludes tenant grant changes while allowing separate invoices to proceed concurrently. After locking the request key and invoice row, the API reads a fresh aggregate. The guarded SQL function independently repeats the lock and aggregate check under `READ COMMITTED`. PY15 left 500 MAD outstanding, PY16 settled exactly, and PY42 verified that the database itself rejected an excess payment. PY20 and PY21 verified one successful audit and receipt after duplicate submission or a discarded response. PY23–PY25 verified rollback before retrying with the original key.

The runner restarted only the P5-A engine for PY46. The original record and receipt survived. It then observed two simultaneous post-insert waits for separate invoices and stopped the P5-A database. Both requests returned `500`. Liveness, readiness, and system status returned `200/503/200`. The same database identifier and volume returned, all three probes returned `200`, and the authenticated payment read returned `200` without a post-outage API restart. No stale-connection error appeared in that probe. PY47 and PY48 confirmed rollback from stored data, not the HTTP status. PY48 then recovered and replayed the original key with one committed result. See `.git/p5a/payment-second.log`. This is evidence for the tested interruption, not automatic recovery from arbitrary commit failures.

The final independent database check across both attempts counted **123 payments, 123 receipts, and 123 successful payment audits**. No paid invoice was overpaid or outside the validated lifecycle. No temporary `py_*` triggers remained.

## Earlier attempts and limitations

The first preflight browser attempt timed out on UI01. Vite returned `403` for files under `.git`. The runner moved to the approved temporary directory without relaxing the allowlist. The failure remains in `.git/p5a/pre/ui-first.json`. The migration container reported the existing optional `libgssapi_krb5.so.2` diagnostic; password authentication and explicit migrations succeeded.

The first payment run recorded 45 passes and 13 failures, zero skips (`.git/p5a/payment-first/py.trx`). PY08, 11, 22, 24, 25, 28, 35, 42, 43, 45, 48, 50, and 56 all encountered PostgreSQL `53300` opening test connections. Only the payment API was running on the project. The per-case fixture created two data sources but implemented only `IAsyncDisposable`, which xUnit 2 doesn't use for test cleanup. The correction implements `IAsyncLifetime` to dispose those pools and HTTP clients per case. The SQL assertions also distinguish the actual aggregate, scale, and evidence errors. The API's 12-connection pool, five-second timeouts, PostgreSQL's 100 slots, and concurrent requests were preserved.

The two-company local POC does not certify security, accounting, tax compliance, or future capacity. Payment dates can be future-dated, free text is not a secret vault, and the POC has no receipt cleanup or accounting close. Correction would require a distinct linked compensating record and policy. No reversal, settlement gateway, journal, or later phase is included.

## Delivery

`main` is one local checkpoint ahead of `origin/main`. P5-A comprises 31 unstaged modified or new paths including these six documents. No staged files, frontend edits, generated test artifacts, or local secrets were included. P5-A was not committed or pushed. P5-B has not started.
