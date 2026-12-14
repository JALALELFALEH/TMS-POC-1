# Phase P3 verification report

**Final status: PASS for the local POC.** FM 33/33, AU 32/32, MT 20/20, browser acceptance, isolated and primary migrations, primary rollout, and all listed P0 checks passed. This is not a production security sign-off.

## Baseline and recovery

- Workspace: `C:\Users\DELL\Desktop\TMS-PRO-POC-01`. Baseline commit `5e6725e5d616e2674ec0e7c4e275bcf684a28908` preserves the previously uncommitted verified P2 changes.
- Preflight passed P0's three direct and proxied checks, all 20 P1 integration tests, and all 32 P2 integration tests. The runtime and migration users did not have superuser or `BYPASSRLS` privileges.
- Backup `.git/p3/before-p3.dump` SHA-256: `6cf47a2bfaaa5fdca293e9b7c62ca09044e79873407170c08e2a5975a9e03f69`. The isolated restore succeeded with `pg_restore --exit-on-error --single-transaction`. It contained two tenant rows, five fictional user rows, six forced RLS tables, and the P2 migration.

## Implementation and API

| Location | Change |
|---|---|
| `backend/src/TmsPro.Modules/FeatureManagement/` | Feature definitions, configured grants, and effective dependency/permission resolution. |
| `backend/src/TmsPro.Infrastructure/Access/` | Relational feature model, migration `20261214142508_FeatureManagement`, RLS policies, control-plane routines, and audit fields. |
| `backend/src/TmsPro.Api/Features/` and `Access/` | Platform company and catalogue routes, commercial policies and audit, tenant-safe feature visibility, and delegation checks. |
| `backend/tools/TmsPro.Migrator/` | Explicit local P3 migration support. |
| `frontend/src/CommercialPages.tsx`, `commercial.css`, and the existing access UI | Platform overview, searchable companies, company details, configuration, history, and tenant POC action. |
| `backend/tests/TmsPro.FeatureManagement.IntegrationTests/`, `frontend/tests/commercial.e2e.mjs` | Real PostgreSQL/HTTP test suite and browser acceptance scenario. |

| Routes under `/api/v1` | Contract |
|---|---|
| `GET /admin/dashboard` | API-derived tenant counts, active definitions, and recent changes. |
| `GET, POST /admin/tenants`; `GET, PATCH /admin/tenants/{id}` | List/search, create, read, and update companies. |
| `POST /admin/tenants/{id}/activate`; `POST /admin/tenants/{id}/deactivate` | Change status without deleting data. |
| `GET /admin/features`; `GET, PATCH /admin/features/{code}` | Read existing definitions and change availability. |
| `GET /admin/tenants/{id}/features`; `PUT /admin/tenants/{id}/features/{code}` | Show configured/effective grants and grant or revoke with a version. |
| `PUT /admin/tenants/{id}/features/{code}/configuration` | Change the typed POC limit with an expected version. |
| `GET /admin/tenants/{id}/configuration-history` | Read append-only commercial history for the company. |
| `GET /tenant/features` | Current enterprise's effective availability and safe configuration. |
| `POST /tenant/configurable-action` | Explicitly enabled Development-only endpoint; requires both permission and entitlement. |

See [feature management](../architecture/feature-management.md), the [control-plane boundary](../architecture/control-plane.md), and [P3 operations](../architecture/p3-operations.md).

## Isolated verification

The migration was first applied as `tmspro_poc_migration` to `tmspro_poc01_p3_test`. The first isolated attempt failed transactionally because a function `SET` clause could not set `app.tenant_id`; replacing it with explicit transaction-local `set_config` plus restoration fixed the migration. The second attempt passed and added the four definitions, the static dependency chain, and the POC feature-permission mapping.

The final isolated image `tms-pro-poc-01-api:p3-final` was built from the pinned SDK/runtime images with locked restore. All 33 real PostgreSQL/HTTP feature cases passed (`33 passed, 0 failed, 0 skipped`). FM30 used an authenticated platform cookie and B's `INVOICING` version captured in process memory before an actual API restart; neither was written to a tracked file.

| ID | Result | Verified behavior |
|---|---|---|
| FM01 | PASS | Platform dashboard counts reconciled; company search found both fixtures; four catalogue definitions were returned. |
| FM02 | PASS | An ordinary tenant administrator could not list companies. |
| FM03 | PASS | Company creation provisioned an existing non-platform identity as its initial administrator; the new membership and company update worked. |
| FM04 | PASS | Deactivating a company denied an existing tenant session's subsequent request. |
| FM05 | PASS | The existing session worked again after reactivation. |
| FM06 | PASS | A platform grant made the POC action effective for Accountant A in the same session. |
| FM07 | PASS | Grants were tenant-specific; a fresh company had no entitlement row and therefore no effective access. |
| FM08 | PASS | Live revocation denied the next request in an already authenticated, still-valid session. |
| FM09 | PASS | A stored RBAC permission did not bypass a missing commercial grant. |
| FM10 | PASS | A commercial grant did not bypass a missing RBAC permission. |
| FM11 | PASS | The configured limit `3` allowed quantities `2` and `3`, and rejected `4`. |
| FM12 | PASS | Anonymous calls returned `401`; spoofed tenant/role headers with a valid session returned `403`. |
| FM13 | PASS | A tenant administrator could not change a company entitlement. |
| FM14 | PASS | Cross-tenant feature reads were denied through the API and forced RLS as the runtime SQL role. |
| FM15 | PASS | Child grants stayed configured but ineffective while a parent grant was revoked; dependency reporting named the parent. |
| FM16 | PASS | Regranting the parent restored the chain; catalogue deactivation blocked it and reactivation restored it. |
| FM17 | PASS | Database constraints rejected cyclic, self, and missing-reference dependency edges. |
| FM18 | PASS | Invalid schema versions, limits, missing fields, and unexpected fields returned `400` without changing the stored version. |
| FM19 | PASS | Independently configured companies enforced their own limits (`3` versus `7`). |
| FM20 | PASS | Tenant role management could not assign an unavailable permission to a new role; no permission row was created. |
| FM21 | PASS | Revoking the feature denied the existing session; its stored RBAC permission remained. |
| FM22 | PASS | Reactivating the feature restored the action for that same existing session. |
| FM23 | PASS | Concurrent A/B requests each observed only their own configured limit. |
| FM24 | PASS | Two concurrent configuration writes with the same version produced one `200`, one `409`, and one version increment. |
| FM25 | PASS | Commercial history carried actor, tenant, feature, outcome, correlation, and before/after values; runtime audit deletion was denied. |
| FM26 | PASS | Forced audit failure returned `500` and rolled back both the configuration write and its audit entry. |
| FM27 | PASS | Revocation preserved existing technical records and the tenant's configuration. |
| FM28 | PASS | Unknown features returned `404`; deactivating a definition and deleting its permission mapping both failed closed. |
| FM29 | PASS | A platform actor without tenant membership was denied both tenant business and tenant feature routes. |
| FM30 | PASS | The pre-restart platform cookie and B's persisted entitlement version survived an actual API restart. |
| FM31 | PASS | In `Production` configuration the configurable-action route returned `404` even with its Development flag enabled. |
| FM32 | PASS | A commercially denied tenant still read ordinary records and permission metadata. |
| FM33 | PASS | P0 liveness, readiness, system status, and authenticated `auth/me` still passed on the P3 image. |

Browser acceptance `frontend/tests/commercial.e2e.mjs` passed against Vite `5174` forwarding to the isolated API on `5182` with local Chrome. It exercised platform grant/configuration, configured limits for A, denial for B, platform-route denial, dependency display, invalid values, live revoke/direct denial, reactivation, and commercial history. Frontend lint reported zero diagnostics and the production build succeeded.

## Regression suites after the P3 changes

The P2 suite was rebuilt from source and rerun against `tmspro_poc01_p3_test` with the isolated API also aliased as `p2-api`; **32 passed, 0 failed, 0 skipped**. The P1 suite was rebuilt and rerun against its own test database; **20 passed, 0 failed, 0 skipped**. An authenticated Administrator A cookie and version were captured in process memory before the real isolated-API restart used by AU28. No seeds, cookies, or database passwords were written to tracked files.

| ID | Result | ID | Result | ID | Result | ID | Result |
|---|---|---|---|---|---|---|---|
| AU01 | PASS | AU09 | PASS | AU17 | PASS | AU25 | PASS |
| AU02 | PASS | AU10 | PASS | AU18 | PASS | AU26 | PASS |
| AU03 | PASS | AU11 | PASS | AU19 | PASS | AU27 | PASS |
| AU04 | PASS | AU12 | PASS | AU20 | PASS | AU28 | PASS |
| AU05 | PASS | AU13 | PASS | AU21 | PASS | AU29 | PASS |
| AU06 | PASS | AU14 | PASS | AU22 | PASS | AU30 | PASS |
| AU07 | PASS | AU15 | PASS | AU23 | PASS | AU31 | PASS |
| AU08 | PASS | AU16 | PASS | AU24 | PASS | AU32 | PASS |

| ID | Result | ID | Result | ID | Result | ID | Result |
|---|---|---|---|---|---|---|---|
| MT01 | PASS | MT06 | PASS | MT11 | PASS | MT16 | PASS |
| MT02 | PASS | MT07 | PASS | MT12 | PASS | MT17 | PASS |
| MT03 | PASS | MT08 | PASS | MT13 | PASS | MT18 | PASS |
| MT04 | PASS | MT09 | PASS | MT14 | PASS | MT19 | PASS |
| MT05 | PASS | MT10 | PASS | MT15 | PASS | MT20 | PASS |

Two preliminary P2 *invocations* failed before any test executed: a PowerShell parser error, then a wrong seed-variable name that produced a login `401`. Both were corrected and the complete suite was rerun from scratch. No security-critical test failed and no failed result is reported as PASS.

## Primary rollout and P0 checks

The verified backup hash was rechecked before applying `20261214142508_FeatureManagement` explicitly to `tmspro_poc01` as `tmspro_poc_migration`. The original PostgreSQL container and `tms-pro-poc-01_postgres-data` volume were retained. After migration the primary EF history contained `20261214135043_IdentityAndAccess` and `20261214142508_FeatureManagement`, with four feature definitions (three future commercial definitions marked unimplemented and one implemented local action), three seeded POC permission assignments, zero tenant entitlement rows, and zero commercial action records. `tenant_features` was forced-RLS. The P2 image was tagged `tms-pro-poc-01-api:p2-baseline` (`sha256:d910b6132313252ff200e5429002504cd2c2a0b009c9cb5cb87dbb3b97849437`); the verified image `sha256:10dc874bec6ea6f707ad228c8bd13824d057c1e3feeaefb068fd9922c9b8cb92` was tagged `tms-pro-poc-01-api:local`. Only Compose service `api` was recreated with `--no-build --pull never --no-deps`.

| Check | Result | Evidence |
|---|---|---|
| P0-DIRECT-LIVE | PASS | `GET http://127.0.0.1:5180/health/live` → `200`. |
| P0-DIRECT-READY | PASS | `GET http://127.0.0.1:5180/health/ready` → `200` after rollout and after recovery. |
| P0-DIRECT-STATUS | PASS | `GET http://127.0.0.1:5180/api/v1/system/status` → `200`. |
| P0-PROXY-LIVE | PASS | Vite `5173` proxy → live `200`. |
| P0-PROXY-READY | PASS | Vite `5173` proxy → ready `200`. |
| P0-PROXY-STATUS | PASS | Vite `5173` proxy → system status `200`. |
| P0-OUTAGE-LIVE | PASS | With PostgreSQL stopped, direct and proxied liveness stayed `200`. |
| P0-OUTAGE-STATUS | PASS | With PostgreSQL stopped, direct and proxied status stayed `200`. |
| P0-OUTAGE-READY | PASS | Both returned `503` with sanitized body `{"status":"unhealthy"}`. |
| P0-RECOVERY | PASS | After PostgreSQL restarted, direct and proxied readiness returned `200`; the container became healthy. |
| P0-PRIVATE-DB | PASS | Compose exposes no `ports` mapping for `postgres`; the container has only `5432/tcp` exposed internally. A separate host process owns host TCP `5432` and was not used. |
| P3-OPENAPI | PASS | The primary OpenAPI document exposes all 12 platform/tenant feature routes. |
| P3-PRIMARY-READY | PASS | The ordinary API `5180` and Vite `5173` were left running and ready. |

An initial outage probe used the wrong direct status path and treated a host-owned `5432` listener as a project port. It was corrected and rerun with `/api/v1/system/status` and container-level port inspection; the table above records the corrected run.

## Privileges, backup, and Git

- `tmspro_poc_runtime` and `tmspro_poc_migration` are both `rolsuper = false` and `rolbypassrls = false`. The API has no migration or seed credential. Seven `tmspro` tables are forced-RLS: the two P1 tables, four P2 tables, and P3 `tenant_features`.
- The platform marker is transaction-local and set only after server-side platform authorization. Platform routines use a fixed search path; please see [control-plane design](../architecture/control-plane.md). Runtime audit deletion was explicitly denied in FM25.
- Backup: `.git/p3/before-p3.dump`, SHA-256 `6cf47a2bfaaa5fdca293e9b7c62ca09044e79873407170c08e2a5975a9e03f69`, verified before the primary migration and before final delivery. No database or volume was reset or pruned. The isolated `tmspro_poc01_p3_test` database was retained; temporary P3 API/rate/Production containers and Vite `5174` were stopped and removed.
- Git baseline: `5e6725e5d616e2674ec0e7c4e275bcf684a28908` preserves the verified P2 state. P3 source and documentation are present in the working tree and were not committed at delivery. `.env` remains ignored; the tracked `.env.example` has empty values only. No cookies, passwords, dumps, or key material are tracked.

## Final status

**PASS for the local POC.** FM 33/33, AU 32/32, MT 20/20, P0 checks, browser acceptance, isolated migration, primary migration, frontend lint/build, and primary rollout all passed. No test is recorded as FAIL or NOT EXECUTED. This is not a production security sign-off: production key management, HTTPS ingress, MFA, distributed throttling, and broader hardening remain outside P3. No invoicing, payments, billing, P4, or P5 behavior was implemented.
