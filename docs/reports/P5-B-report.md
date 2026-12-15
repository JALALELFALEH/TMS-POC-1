# P5-B — Browser payment integration

**Status: PASS within the isolated local POC scope.** This is not a production, fiscal, accounting or security certification, and P6 was not started.

## Checkpoint and environment

- Workspace `C:\Users\DELL\Desktop\TMS-PRO-POC-01`, branch `main`, no push or commit. Base checkpoint `4051d60f9f206ee29b82cadcb3bc383228e5fefa` (`feat: implement transactional payment engine with overpayment protection`).
- Dedicated Compose project `tms-pro-poc-01-p5b`: API `http://127.0.0.1:5680`, Vite `http://127.0.0.1:5690`, private PostgreSQL with no host port. The allowed Development database name `tmspro_poc01_p5a_test` is used **inside this separate server and volume**; no backend allowlist or financial rule was changed. Cookies are isolated as `tms-p5b-*` and the proxy targets only `5680`.
- Baseline dump `.git/p5b/source.dump`, SHA-256 `82A55FBD11DFE9B2E78F2260FE6E5577CD52C21A1EA8866383B6DC8C1762EEF3`; initial state 4 tenants, 19 users, 144 invoices, 163 clients, 123 payments, 123 receipts, 14 forced-RLS tables and zero overpaid invoices. Final restore used `pg_restore --no-owner --exit-on-error` **with** the dump's grants; `--no-privileges` was removed after it caused `42501` at login.

## Preflight (before frontend changes)

| Suite | Result | Evidence |
|---|---:|---|
| Invoice unit | 37/37 | `.git/p5b/pre/invoice-unit.trx` |
| Payment unit | 18/18 | `.git/p5b/pre/payment-unit.trx` |
| Tenancy MT | 20/20 | `.git/p5b/pre/p1.trx` |
| Access AU | 32/32 | `.git/p5b/pre/p2.trx` |
| Feature FM | 33/33 | `.git/p5b/pre/p3.trx` |
| Customers CL | 28/28 | `.git/p5b/pre/p4a.trx` |
| Invoice IV | 59/59 | `.git/p5b/pre/iv.trx` |
| Payments PY | 58/58 | `.git/p5b/pre/payment/py.trx` |
| Browser UI | 28/28 | `.git/p5b/pre/results.json` |
| **Total** | **313/313** | No skips |

IV and PY interrupted real PostgreSQL transactions, observed `500`, direct P0 `200/503/200`, and restored the same system identifier/volume. Rejected first attempts are preserved in `.git/p5b/pre/p1-first.trx` and `.git/p5b/pre/ui-first.json`; only fixture/environment corrections were applied.

## Implementation

French payment list/detail, invoice summary and history, customer-scoped invoice selection, MAD confirmation, decimal-string checks, authorization-aware controls and actor/tenant-scoped uncertain-outcome recovery are implemented in `frontend/src/business/Payments.tsx`, `paymentDecimal.ts` and `paymentRecovery.ts`. Routing, links, minimal styling and the cookie-isolating proxy extend the existing React shell through `AccessApp.tsx`, `BusinessArea.tsx`, `Customers.tsx`, `Invoices.tsx`, `business.css` and `vite.config.ts`. No backend source, schema, RLS, grant or transaction rule was changed.

The form normalizes grouped French decimals to two-place MAD strings and compares `BigInt` cents only for input validation; authoritative totals, balances and statuses always come from `/invoices/{id}/payment-summary`. A fresh summary is fetched before confirmation and conflicts never auto-reduce an amount. Create without `payments.read` is intentionally blocked in the browser because no authoritative balance can be displayed. Pending recovery storage contains only the actor/tenant-scoped key, invoice ID and equivalent request body — no credentials, CSRF token or secret — and replay is always explicit after entitlement and authoritative-summary checks. A `500`, timeout or idempotency conflict is never treated as proof of rollback.

## Accepted browser verification — PU01–PU32

Evidence: `.git/p5b/pu-ninth/results.json`, `table.md` and ten screenshots. Every case ran against real React, cookie-authenticated HTTP and the isolated PostgreSQL server.

| Case | Focus | Result |
|---|---|---|
| PU01 | Liste des règlements rendered from real API | PASS |
| PU02 | Method filter, pagination and API page agreement | PASS |
| PU03 | Immutable receipt detail | PASS |
| PU04 | Server-confirmed unpaid balance | PASS |
| PU05 | Full settlement, audit evidence and paid status | PASS |
| PU06 | Partial payment and partial status | PASS |
| PU07 | Cent-level accumulation | PASS |
| PU08 | Remaining balance settled without overpayment | PASS |
| PU09 | Customer-scoped invoice selection and posting | PASS |
| PU10 | Zero and negative amounts rejected | PASS |
| PU11 | More than two decimals rejected | PASS |
| PU12 | Sub-MAD positive amount accepted exactly | PASS |
| PU13 | Overpayment blocked in UI and API (`409`) | PASS |
| PU14 | Draft invoice cannot be paid | PASS |
| PU15 | Zero-total invoice cannot be paid | PASS |
| PU16 | Double-click uses one idempotency key | PASS |
| PU17 | Lost response resolved by explicit same-key replay | PASS |
| PU18 | Pending recovery survives reload | PASS |
| PU19 | Concurrent settlement yields `201`/`409`, no silent adjustment | PASS |
| PU20 | `PARTIAL_PAYMENTS` off allows only full settlement | PASS |
| PU21 | Full settlement still works after partial feature is restored | PASS |
| PU22 | `PAYMENTS` off hides creation and API returns `403` | PASS |
| PU23 | `INVOICING` off hides creation and API returns `403` | PASS |
| PU24 | History and summary remain readable after revocation | PASS |
| PU25 | Runtime permission revocation blocks POST/summary | PASS |
| PU26 | Read-only member cannot see or call payment creation | PASS |
| PU27 | Tenant B receives `404` for tenant A payment/invoice | PASS |
| PU28 | Tenant switch clears financial view and cookies | PASS |
| PU29 | Platform actor without tenant receives `403` | PASS |
| PU30 | Real DB interruption, `500`, direct `200/503/200`, same volume, no committed payment, original-key replay | PASS |
| PU31 | Payment mutation rejected by DB; invoice stays `Validated` | PASS |
| PU32 | Independent SQL query finds zero overpaid invoices | PASS |
| **Total** | | **32/32 PASS** |

Rejected attempts remain under `.git/p5b/pu-first/` through `.git/p5b/pu-eighth/`: same-hash navigation, zero-vs-negative message distinction, a transient proxy disconnect, proxied `500` vs direct `503`, stale tenant selection, and a fixture `GROUP BY` error. None changed a financial assertion or database guard. The accepted run probes the API directly during outage because the Vite proxy can transiently return `500`.

## Post-change regressions and builds

| Check | Result | Evidence |
|---|---:|---|
| Frontend `npm ci`, lint (`--deny-warnings`), build | PASS | `.git/p5b/post/p5b-npm-ci.log`, `p5b-lint.log`, `p5b-build.log` |
| Backend locked restore and Release build | PASS | 0 warnings, 0 errors |
| Invoice unit | 37/37 | `.git/p5b/post/p5b-post-invoice-unit.trx` |
| Payment unit | 18/18 | `.git/p5b/post/p5b-post-payment-unit.trx` |
| Existing P4-C browser regression (28 assertions, adapted only for isolated ports/container/DB/cookie namespace) | 28/28 | `.git/p5b/ui-reg5/results.json`, `run.log` |
| Payment integration PY after frontend changes | 58/58 | `.git/p5b/post-payment4/py.trx`, `.git/p5b/post-payment4.log` |

The first three post-change payment integration attempts failed because the restored dump gives `admin-a` three memberships and the C# fixture did not select a tenant; a later attempt also hit `42501` because `--no-privileges` stripped the dump's schema grant. Those failures are preserved in `.git/p5b/post-payment*.log` and were not counted. The accepted rerun used an ignored fixture copy outside the repo with only explicit `auth/select-tenant` (`A`, or `B` for `admin-b`) and a private-network `p5a-api` alias for the fixture's hardcoded host. No assertion, backend rule, grant or timeout was weakened. It reproduced two interrupted postings (`500`), direct outage `200/503/200`, recovery on the same system identifier/volume, and original-key replay.

## Final financial-state inspection

`.git/p5b/final-sql.log` records the state after all suites: 186 payments, 186 idempotency receipts, 210 invoices, 227 clients; `payments` and `payment_idempotency` have `row_security=t` and `force_row_security=t`; runtime privileges are exactly `SELECT` on `payments` and `INSERT,SELECT` on `payment_idempotency`; the zero-overpayment aggregate query returns `0`; 186 successful `payment.create` audits. `.git/p5b/final-runtime.log` records final health `200/200/200` and Vite `200`. The API keeps an internal `p5a-api` alias solely for the integration harness; no production service or other project's database is reachable through the P5-B proxy.

## Deviations and limitations

- The database name is unchanged from P5-A but lives on a separate server/volume because the Development allowlist rejected a new name. This avoided any backend guard change.
- The C# integration harness required explicit tenant selection and a network alias; this is test-only and does not alter application authorization.
- Browser `localStorage` is not a ledger; P7/P8 must review privacy and retention of pending payloads.
- No reversal, correction, deposit, allocation, accounting export, gateway, production hardening or P6 work was performed.

## Git status

Uncommitted and unpushed on `4051d60f9f206ee29b82cadcb3bc383228e5fefa`:

```text
 M frontend/src/AccessApp.tsx
 M frontend/src/business/BusinessArea.tsx
 M frontend/src/business/Customers.tsx
 M frontend/src/business/Invoices.tsx
 M frontend/src/business/business.css
 M frontend/vite.config.ts
?? docs/architecture/P5-B-plan.md
?? docs/architecture/p5b-frontend-integration.md
?? docs/architecture/p5b-operations.md
?? docs/reports/P5-B-report.md
?? frontend/src/business/Payments.tsx
?? frontend/src/business/paymentDecimal.ts
?? frontend/src/business/paymentRecovery.ts
?? frontend/tests/p5b.e2e.mjs
```

All logs, dumps, TRX files and screenshots are under ignored `.git/p5b/`; no evidence or secret was added to tracked source.

## Final acceptance on the published checkpoint — 2026-12-15

**PASS for the isolated local POC: 345/345 accepted, zero failures or skips in the accepted runs.** The original preflight, failed runs and resolutions above are retained. Published `main` and `origin/main` were both `56a5fdf61521d4c77ffa962f97ab45332dbd0756` in the clean Windows checkout `C:\TMS-ERP\TMS-POC-1`. That commit already contains all 14 approved P5-B frontend/test/documentation paths; its parent is P5-A `4051d60`. There is no backend diff between the two. No second feature commit, empty commit, history rewrite or push was needed.

The 172 pre-P5 integrations were not documented as post-change results in the original handoff. They were therefore rebuilt from the published tree and run serially against PostgreSQL 18.7 with the P5 migrations and the published API in a new `tms-pro-poc-01-p5-final-56a5fdf` project. The runner used pinned Linux SDK `10.0.405`, private test databases and aliases, a new fixture seed, and the original test assertions. Unused fixture APIs were stopped before the customer suite. IV48 retained its authenticated session through an API restart; for IV49 the runner observed the real in-transaction waiter before stopping only the new project's database, obtained `500` and health `200/503/200`, restored the same database/volume, and the test recovered with the original key.

| Suite | Accepted | Evidence |
|---|---:|---|
| Invoice unit | 37/37 | Fresh `TmsPro.Invoicing.UnitTests.trx`; agrees with original post-change report |
| Payment unit | 18/18 | Fresh `TmsPro.Payments.UnitTests.trx`; agrees with original post-change report |
| P1–P4 integrations | 172/172 | Fresh `p1.trx` MT01–20, `p2.trx` AU01–32, `p3.trx` FM01–33, `cl.trx` CL01–28, `iv.trx` IV01–59; every ID checked |
| Payment integration | 58/58 | Original P5-B post-change PY01–58 and retained failure/recovery evidence above |
| P4-C Playwright | 28/28 | Original P5-B post-change UI01–28 acceptance above |
| P5-B Playwright | 32/32 | Original P5-B PU01–32 acceptance above |
| **Total** | **345/345** | Each suite counted once |

The original `.git/p5b/` evidence directory stays in its verification workspace; its payment and browser runs are **report-backed**, not fresh executions on this checkout. Fresh TRX files here are under the local `tms-p5-final-56a5fdf/results` staging directory outside Git. Strict frontend lint, locked npm install and production build also passed here.

Financial evidence reviewed: zero overpaid invoices and matched payments/receipts/success audits (original final SQL, PU32); validated invoice and payment immutability (PY40–43, PY57, PU31); atomic payment/audit/receipt handling (PY20–25, PY47–48); concurrent settlement (PY15–17, PY42, PU19); same-key uncertain-outcome recovery (PY21, PY48, PU17–18, PU30); forced RLS and unchanged restricted grants (PY36–41, PY50 and final SQL); entitlement enforcement and separately authorized historical reads (PY27–33, PY55, PU20–25). P7/P8 still require independent security/privacy, accounting/fiscal, and operational review.

The new validation API uses loopback `5680`; P5-B Vite uses `5690`. Previous projects and volumes were not changed. The next authorized phase is P6 integration of the existing modules and a cross-module browser journey, not new financial rules.
