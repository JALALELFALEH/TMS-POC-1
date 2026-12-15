# Operate the isolated P5-B browser fixture

Run from the authorized repository root on Windows PowerShell 7 with Docker Desktop `desktop-linux`, SDK `10.0.405`, pinned browser dependencies and ignored local fictional fixture passwords. Do not copy local secrets or generated evidence into Git.

## Environment

- Dedicated Compose project `tms-pro-poc-01-p5b`; PostgreSQL has **no host port** and uses its own persistent `postgres-data` volume and private database network.
- Dedicated API `tms-pro-poc-01-p5b-api` on `127.0.0.1:5680`, built from the accepted P5-A image. For the Development database allowlist, the P5-B project's database is named `tmspro_poc01_p5a_test`. This is a **different server and volume** from P5-A despite the allowed name; no backend guard was widened.
- Browser frontend: run `npm.cmd run dev -- --mode p5b` from `frontend/` on `127.0.0.1:5690`. Its own Vite proxy targets **only 5680**, including auth and money routes. It rewrites a P5-B-specific cookie namespace. Do not access financial routes through another project's API.
- Temporary isolated legacy regression API `5682`, fixture setup API `5683`, and staged P4-C browser `5691` are not the P5-B application. Stop unused fixture APIs before running payment or outage tests to avoid exhausting PostgreSQL slots.

## Backup and baseline

The `pg_dump -Fc` source is `.git/p5b/source.dump`, SHA-256 `82A55FBD11DFE9B2E78F2260FE6E5577CD52C21A1EA8866383B6DC8C1762EEF3`. It restored in one transaction with `pg_restore --exit-on-error` to the dedicated P5-B server. At restoration, the database had 4 tenants, 19 users, 144 invoices, 146 lines, 163 clients, 123 payments, 123 receipts and 14 forced-RLS tables; the payment aggregate never exceeded invoice TTC.

Original baselines and first-failure evidence live under `.git/p5b/pre/`. Existing P4-C browser fixtures use a disposable staged frontend outside the repo and rewrite only fixture ports, Docker names and the new cookie prefix. Keep the original 28 assertions and real concurrency. See [P5-A operations](p5a-operations.md) for payment suite orchestration and archived P1/P3/P4-A database restoration.

## Verify

```powershell
dotnet restore backend/TmsPro.slnx --locked-mode
dotnet build backend/TmsPro.slnx -c Release --no-restore
dotnet restore backend/tests/TmsPro.Payments.UnitTests --locked-mode
dotnet restore backend/tests/TmsPro.Payments.IntegrationTests --locked-mode
npm.cmd ci --prefix frontend --prefer-offline
# Run the next two commands from frontend/:
npm.cmd run lint -- --deny-warnings
npm.cmd run build
```

For a fresh baseline, recreate the private database and restore `.git/p5b/source.dump` with `pg_restore --no-owner --exit-on-error` from a file copied inside the P5-B PostgreSQL container. Do **not** add `--no-privileges`: the dump is the authority for the runtime schema and table grants, and stripping them makes authentication fail with `42501`. Confirm `123` payments and `123` idempotency receipts, `has_schema_privilege('tmspro_poc_runtime','tmspro','USAGE') = t`, API readiness `200`, and then restart the API to drop stale pools.

For the post-change payment integration rerun, build an ignored copy of the existing C# fixture outside the repository. The only harness adaptation is an explicit `auth/select-tenant` after login (`A` by default, `B` for `admin-b`) because the restored dump gives `admin-a` three memberships. The API container also carries an additional `p5a-api` alias on the private P5-B database network to satisfy the fixture's hardcoded client host. No backend rule, grant, financial assertion or security check is changed. Run `.git/p5b/run-payment-post.ps1` with that temporary assembly; accepted evidence is `.git/p5b/post-payment4/py.trx` and `.git/p5b/post-payment4.log`. Earlier failed harness attempts remain in `post-payment*.log` and were not counted.

For the new browser suite, load only the ignored `POC_SEED_*_PASSWORD` variables into the process environment. Chrome is supplied through `POC_CHROME_PATH`; store screenshots/results in `.git/p5b/pu/`, not `frontend/`:

```powershell
$env:POC_CHROME_PATH = 'C:\Program Files\Google\Chrome\Application\chrome.exe'
$env:POC_P5B_ARTIFACTS = (New-Item -ItemType Directory -Force .git/p5b/pu).FullName
node.exe frontend/tests/p5b.e2e.mjs
```

The browser suite writes individual `PU01`–`PU32` results and captures screenshots. It uses real cookie-authenticated UI requests and direct database evidence through the **named P5-B test container**. Its in-transaction outage test interrupts only that project's PostgreSQL. No financial mocks or production service are used. Create a distinct result directory for each repeated attempt.

At start and recovery, probe `/health/live`, `/health/ready`, and `/api/v1/system/status` on the P5-B API. A real PostgreSQL interruption should leave liveness/status `200` and readiness `503`; the API and **same PostgreSQL system identifier and volume** must return afterwards. A `500` is not proof of rollback. Reuse the original key and inspect committed payment, receipt, audit and invoice aggregate. Inspect SQL ownership, forced RLS, runtime grants and zero overpaid invoices. Do not disable protections or extend client timeouts to make a case pass.

The P5-B page has no correction/reversal, gateway, accounting or production certification. Follow-up P7 and P8 must independently review security, privacy of browser-stored pending payloads, accounting/fiscal controls, backup/restore practice, operational monitoring and production-scale behavior before any real deployment.
