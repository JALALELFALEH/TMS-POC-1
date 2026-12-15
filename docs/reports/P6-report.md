# P6 — Global application integration acceptance

**Status: PASS for the isolated local POC.** All 20 new global scenarios passed, bringing accepted coverage to **365/365**: 345 P5 baseline cases and 20 freshly executed P6 cases. This is cumulative acceptance evidence, not a fresh 365-case execution against one process. No production security, fiscal, accounting or accessibility certification is implied.

## P5 acceptance and Git

Workspace `C:\TMS-ERP\TMS-POC-1`, `main`. Published P5-B checkpoint and `origin/main`: `56a5fdf61521d4c77ffa962f97ab45332dbd0756`. The remote was checked directly without merging or rewriting history. The published feature commit already contained P5-B; no empty or duplicate P5 commit was made. The [P5 final acceptance addendum](P5-B-report.md#final-acceptance-on-the-published-checkpoint--2026-12-15) records the fresh missing 172 regressions, the accepted 173 post-change cases, and the reviewed financial checks. Earlier failed runs and their resolutions remain in the original reports.

## Implementation and environment

P6 adds an integrated shell, current-route and keyboard navigation, tenant-bound admin writes, effective-feature refresh, and a fail-closed screen when session checks cannot reach the API. Authentication expiration requires sign-in again. A connection retry refreshes session and reads only; it does not replay financial writes. Customer, invoice, payment, tenant administration and platform management components are reused. No backend source, schema, grant, financial calculation, transaction, migration or dependency changed.

The fixture is `tms-pro-poc-01-p6-56a5fdf` on the local Docker Desktop Linux context, with a single pinned ASP.NET API and a private PostgreSQL 18.7 instance using its own volume and fresh fictional credentials. Runtime has no migration credential. [Frontend](http://127.0.0.1:5790/#/login) proxies all routes to [API](http://127.0.0.1:5780/health/ready); there are no separate upstreams by module. No older project or volume was modified. The separate P5 replay uses frontend `5690` and API `5680`.

## Test coverage

| Suite | Accepted count | Evidence basis |
|---|---:|---|
| Invoice unit | 37/37 | Fresh locked P5 checkpoint test run in Linux SDK |
| Payment unit | 18/18 | Fresh locked P5 checkpoint test run in Linux SDK |
| P1–P4 integration | 172/172 | Fresh post-P5 MT20, AU32, FM33, CL28, IV59; real PostgreSQL |
| Payment integration | 58/58 | Accepted P5-B post-change evidence, reviewed against unchanged backend |
| P4-C Playwright | 28/28 | Accepted P5-B post-change browser evidence |
| P5-B Playwright | 32/32 | Accepted P5-B post-change browser evidence |
| **P5 baseline** | **345/345** | Mixed fresh and original accepted evidence as noted |
| P6 customer-to-payment Playwright | 20/20 | Fresh `frontend/tests/p6.e2e.mjs` run, real P6 application and PostgreSQL; all IDs verified |
| **Accepted coverage** | **365/365** | Zero failed or skipped cases in the accepted runs; earlier nonaccepted attempts are retained |

Locked npm installation, strict lint and production build passed. The API was built with the pinned .NET SDK and runtime images and the existing migrations were applied explicitly. Prior-browser sources and assertions were not edited. No P1–P5 assertion, rule or timeout was changed. The older payment and browser raw files from the original Windows verification workspace were not available in this checkout; the original accepted report evidence is retained and identified as such in the table.

The first GI invocation (`gi-403572a3`) failed at the tenant selector because its `<option>` and the visible summary matched the same test locator. The second (`gi-d512f96e`) passed GI01–GI17 but exposed that an internal navigation during API outage did not trigger the shell outage check. Protected route changes now recheck session with a bounded read-only request. The completed rerun (`gi-a31536f2`) passed GI01–GI20 without changing the outage assertion. Failed attempt evidence remains in local staging.

## Global scenarios

| ID | Result | Verified |
|---|---|---|
| GI01 | PASS | Login with multiple memberships, then choose and verify the authorized tenant. |
| GI02 | PASS | Platform enables `INVOICING`, `PAYMENTS`, and `PARTIAL_PAYMENTS` through the existing commercial UI. |
| GI03 | PASS | Tenant admin creates a fictional user/role, delegates held read permission, and assigns the role. |
| GI04 | PASS | Limited user sees authorized navigation only; direct payment UI and API are denied. |
| GI05 | PASS | Customer create, edit, deactivate without loss, and reactivate. |
| GI06 | PASS | Free-form invoice draft and validation, with confirmed MAD total and customer snapshot. |
| GI07 | PASS | Exact partial posting `37.25` MAD leaves `62.75` MAD outstanding. |
| GI08 | PASS | Remaining `62.75` MAD settles exactly with `0.00` outstanding. |
| GI09 | PASS | Customer links to invoice and both postings; SQL matches postings, receipts and audit records, with zero overpaid invoices. |
| GI10 | PASS | Revoked partial entitlement is observed in the existing session; UI and API reject partial posting. |
| GI11 | PASS | Revoked payments entitlement removes creation and denies the direct API. |
| GI12 | PASS | Revoked invoicing entitlement blocks new invoices and dependent payments without sign-out. |
| GI13 | PASS | Authorized invoice, settlement summary and immutable payment history remain readable. |
| GI14 | PASS | A→B→A switch clears stale business data and rejects direct reads of A records under B. |
| GI15 | PASS | Revoking the held permission hides the client link and blocks the active session's next direct read. |
| GI16 | PASS | Expired session returns to sign-in; old cookie replay returns `401`; new sign-in does not restore revoked rights. |
| GI17 | PASS | Platform account has no implicit tenant business access. |
| GI18 | PASS | Real API outage hides protected data; explicit retry restores reads without replaying a write or changing the PostgreSQL system identifier. |
| GI19 | PASS | Direct receipt route survives refresh and marks its navigation item current. |
| GI20 | PASS | 360-pixel layout, keyboard skip and focus, and all browser HTTP module requests kept on the one P6 origin. |

Final readiness returned `200` through the P6 API and frontend proxy. Independent SQL on the named P6 database found four invoices, four payments, four payment receipts, four matching successful audit entries, 14 forced-RLS tables, and zero overpaid or nonvalidated paid invoices across the retained fixture history. Runtime grants remained `SELECT` on payments and `INSERT,SELECT` on receipts. Runtime and migration logins were neither superusers nor RLS bypass roles.

## Screenshots and handover

Actual Playwright captures and `results.json` are outside Git at `%LOCALAPPDATA%\Temp\opencode\tms-p6-56a5fdf\gi-a31536f2\`. Captures: `GI01-entreprise.png`, `GI02-fonctionnalites.png`, `GI06-facture-validee.png`, `GI07-acompte-confirme.png`, `GI09-parcours-solde.png`, `GI18-indisponibilite.png`, `GI20-mobile.png`. No credentials or authentication state were written to the evidence.

`main` remains at the published P5-B commit; the P5 addendum and nine P6 source/test/documentation paths are working-tree changes, with nothing staged or pushed. No acceptance scenario remains unresolved.

## Limits and scope

No new financial rules, transport, PDF, offline mode, gateway, credit notes, refunds, approval, Redis, microservices or scale benchmarks. UI text is still partly bilingual; manual assistive-technology and production accessibility reviews remain. The test deployment uses loopback development cookies and a Vite proxy, not production ingress. Browser-local pending payloads still need security/privacy review and are not proof of commit or rollback. P7/P8 also need independent accounting/fiscal and operational controls. No Git history was rewritten or pushed. No P7 work started.
