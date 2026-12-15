# Operate the isolated P6 fixture

Use the verified local repository and the explicit Docker Desktop `desktop-linux` context. This document describes a fictional local POC, not deployment to an existing database or production service.

| Resource | Isolated target |
|---|---|
| Compose project | `tms-pro-poc-01-p6-56a5fdf` |
| PostgreSQL | `tms-pro-poc-01-p6-56a5fdf-postgres-1`; application DB `tmspro_poc01`; no published port |
| API | `tms-pro-poc-01-p6-56a5fdf-api-1`, `http://127.0.0.1:5780` |
| Frontend | `http://127.0.0.1:5790`, Vite `--mode p6`, distinct `tms-p6-*` cookies |

## Start and recover

Use a dedicated Compose project name, the committed Compose file, a local-only override for the dedicated API image tag and API port `127.0.0.1:5780`, and an ignored environment file with fresh local credentials. Check names, port conflicts, local named-pipe context, database network and fresh volume ownership before the first startup. For a project already created, start only the known existing project containers; do not recreate another project's services or reset volumes.

On the new fixture only, explicitly run the locked/published migrator using the migration login and `tmspro_poc01 seed` from the private project network. The API receives only the runtime credential. Do not reuse another project's credentials or publish PostgreSQL. GI01 and GI14 need the fictional Administrator A to have a second active membership in B with only a B read-only role (`clients.read`, `invoices.read`, `payments.read`, and optionally `tenant.profile.read`); this is an isolated fixture setup, not a new application permission. Seeded Tenant B administrators and the platform account otherwise retain their normal roles. Financial fixture features are toggled through the actual platform UI.

Start the frontend from `frontend/` using the pinned Node/npm toolchain:

```powershell
npm.cmd ci
npm.cmd run lint -- --deny-warnings
npm.cmd run build
npm.cmd run dev -- --mode p6
```

Check `/health/live`, `/health/ready`, and `/api/v1/system/status` through the direct API and the same-origin proxy. Confirm there is only one upstream API for this profile.

## Global integration tests

Load fictional `POC_SEED_*_PASSWORD` values only into the test process. Use the locked Playwright package and local Chrome for Testing. The evidence directory must be new, writable and outside the worktree:

```powershell
$env:POC_CHROME_PATH = 'C:\path\to\chrome.exe'
$env:POC_P6_ARTIFACTS = Join-Path $env:LOCALAPPDATA "Temp\opencode\p6-gi-$([Guid]::NewGuid())"
node.exe frontend/tests/p6.e2e.mjs
```

`p6.e2e.mjs` refuses an unexpected Docker endpoint, project, network or port. It writes separate GI01–GI20 results and screenshots without persisting authentication state. GI16 expires only its newly created viewer's sessions in the dedicated database; GI18 stops and restores only the dedicated API, never PostgreSQL. The fixture intentionally retains fictional customers and immutable financial history. Use distinct result directories and run suites serially to avoid connection exhaustion. Do not delete a database or volume between runs.

Existing regressions keep their documented pre-P6 fixture lifecycles, independent cookie namespaces and real restart/outage evidence; see [P5-B operations](p5b-operations.md) and the [P5-B acceptance addendum](../reports/P5-B-report.md#final-acceptance-on-the-published-checkpoint--2026-12-15).
