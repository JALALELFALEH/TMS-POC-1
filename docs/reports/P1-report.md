# Phase P1 verification report

**Final Phase P1 status: PASS.** xUnit reported 20 passed, 0 failed, and 0 skipped on the isolated PostgreSQL test database. The suite also passed after the P1 API replaced the P0 API. No P1 acceptance blockers remain.

**Verification date:** 2026-12-14  
**Workspace:** `C:\Users\DELL\Desktop\TMS-PRO-POC-01`

## Baseline and recovery

- Before edits, the P0 API returned successful liveness, readiness, and system status responses. Vite forwarded the checks. The existing roles, grants, Compose configuration, and initially empty application schema matched the P0 report.
- Git baseline: `62d25b1167cde43925574f0381afe91cb2c046de`. Local `.env` remained ignored and untracked.
- The custom PostgreSQL backup is stored locally at `.git/p1-backups/p0-tmspro_poc01.dump`, SHA-256 `bbbbc96f00dfa5a2e5546ca071ebeff11df2cdac5dd7e758f50277def8cc313d`. `pg_restore --exit-on-error --single-transaction` restored it to the new `tmspro_poc01_p1_test` database. The restored schema ownership, access grants, and empty application tables matched the baseline.

## Implementation

- `backend/src/TmsPro.Modules/Tenancy/`: control-plane tenant and two isolation fixtures.
- `backend/src/TmsPro.Infrastructure/`: immutable tenant scope, explicit transaction-local setting, EF filters and write checks, versioned migration, forced RLS, and least-privilege grants.
- `backend/tools/TmsPro.Migrator/`: explicit migration command using the migration identity and only allowing the primary and isolated test database names.
- `backend/tests/TmsPro.Tenancy.IntegrationTests/`: xUnit fixtures using the restricted runtime identity against real PostgreSQL.
- The frontend source and P0 HTTP contracts were preserved. P1 exposes no tenant directory, selector, or business endpoint.

## Primary POC rollout and regression checks

| Check | Result | Evidence |
|---|---|---|
| Migration identity and repeat run | PASS | `20261214132100_InitialTenancy` was applied first to `tmspro_poc01_p1_test`, then to `tmspro_poc01`, under `tmspro_poc_migration`. A repeat run on the primary database left one migration entry. |
| Seed and volume | PASS | Entreprise A and Entreprise B have the expected stable UUIDs. Both isolation tables on the primary database are empty and have forced RLS. Test records exist only in the isolated test database. The original `tms-pro-poc-01_postgres-data` volume was preserved. |
| Build and frontend | PASS | Locked backend restore, build, and Release publish succeeded. The frontend lint and production build passed with no frontend source changes. |
| API, frontend proxy, and credentials | PASS | Direct and proxied liveness, readiness, and system status worked on the final API. OpenAPI still described the three P0 endpoints; a request to `/api/v1/tenants` returned `404`. The API received only the runtime credential. |
| P0 outage and recovery on P1 | PASS | With PostgreSQL stopped, readiness returned sanitized `503` directly and through Vite. Liveness and system status still returned `200`. Starting PostgreSQL restored readiness on both ports without an API restart. |

The API runs at `http://127.0.0.1:5180` and the existing status page at `http://127.0.0.1:5173`. PostgreSQL is healthy on the internal Compose network.

The final local API image is `sha256:1191a831dc96af21081c1d2213699ce1c2d0e24a2efdef0bea5a514b58972987`. To avoid a registry pull or a remote package restore, the Release publish was packaged into the already-local P0 API image in a stopped staging container with networking disabled and no application secrets. The runtime version, non-root user, entry point, and existing Compose configuration were preserved. The original API image remains tagged `tms-pro-poc-01-api:p0-baseline`.

## xUnit verification

The test project uses xUnit `2.9.3`, test adapter `2.8.2`, and Microsoft.NET.Test.Sdk `17.14.1`. Tests were restored from the local NuGet cache and run with the pinned .NET SDK container. Existing dependencies and PostgreSQL `18.7` were retained. No remote services were contacted.

| ID | Result | Evidence |
|---|---|---|
| MT01 | PASS | A can read its own row. |
| MT02 | PASS | B can read its own row. |
| MT03 | PASS | A cannot read B's row; B still sees it. |
| MT04 | PASS | Unfiltered bulk update affected zero B rows; the original description remained. |
| MT05 | PASS | Unfiltered bulk delete affected zero B rows; B's row remained. |
| MT06 | PASS | EF rejected conflicting ownership and raw SQL received `42501`; no row appeared under B. |
| MT07 | PASS | The application denied an absent scope; unscoped SQL saw zero rows in both protected tables and could not insert. |
| MT08 | PASS | Empty and unknown application scopes were denied. Empty, malformed, and unknown settings resolved no tenant, returned no rows, and could not insert. |
| MT09 | PASS | EF and database column grants rejected ownership changes; the row remained under its original tenant. |
| MT10 | PASS | A duplicate in one tenant received `23505`; the existing row remained. |
| MT11 | PASS | The same reference was usable by both tenants. |
| MT12 | PASS | A valid same-tenant link succeeded; a cross-tenant link received `23503` and did not persist. |
| MT13 | PASS | Removing query filters still did not expose B's record or link to A. |
| MT14 | PASS | Raw SQL under A could find an A row and could not find B rows. |
| MT15 | PASS | A/B reused the same `pg_backend_pid()` with a one-connection pool. Between transactions, the tenant setting was absent or empty, and unscoped reads returned no rows. |
| MT16 | PASS | Forty concurrent A/B operations checked ownership on every returned row. |
| MT17 | PASS | Rollback discarded the inserted row and cleared tenant state on the same physical connection. B could use that connection afterwards. |
| MT18 | PASS | An application exception and a database call using a canceled token, each after a write, rolled back changes and cleared state. B then used the same physical connection. |
| MT19 | PASS | Forced RLS and role attributes were verified. Role assumptions, policy changes, DDL, `TRUNCATE`, and reads of control-plane and migration history tables were denied. |
| MT20 | PASS | The API returned healthy liveness and readiness and an `ok` system status without tenant context. |

See [the isolation decision](../decisions/0003-shared-tables-tenant-isolation.md) and [migration and test instructions](../architecture/p1-operations.md) for the trust boundary and reproduction steps.
