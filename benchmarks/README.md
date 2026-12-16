# P8 benchmarks

The existing application is the system under test. Use only fresh, fictional, isolated P8 projects on Docker Desktop; do not point these scripts at P0–P7 or external URLs. See [the frozen thresholds and safety gates](../docs/architecture/p8-performance-operations.md).

## Toolchain and environment

Use the repo's pinned .NET SDK/runtime and PostgreSQL images, locked npm dependencies, Chrome for Testing with Playwright, and Grafana k6 **1.5.0** (verify the release checksum). Keep all evidence and credentials in a restricted directory outside Git. On Windows, run Docker Desktop in the `desktop-linux` context and use PowerShell 7. The API (`127.0.0.1:5980`) uses Release binaries with the local Development HTTP cookie exception. Its business rules, production authentication rate limit, RLS, authorization and financial constraints are unchanged; custom POC routes are disabled and EF SQL command logging is suppressed. OpenAPI is still Development-only; do not publish the benchmark port.

## Provision and seed

Create two external environment files, one with fresh independent 64-character uppercase hex `POC_DB_{BOOTSTRAP,MIGRATION,RUNTIME}_PASSWORD` values and a second with fictional `POC_SEED_{PLATFORM,ADMIN_A,ACCOUNTANT_A,ADMIN_B,EMPLOYEE_B}_PASSWORD` values meeting the existing Identity rules. Restrict file permissions; never paste their contents into logs. Use the locked build of `backend/tools/TmsPro.Migrator` published outside Git (`dotnet restore … --locked-mode`, then `dotnet publish … -c Release --no-restore -o …`).

```powershell
./benchmarks/seed/provision.ps1 -Project $project -DbEnvironment $dbEnv `
  -SeedEnvironment $seedEnv -MigratorDirectory $migrator
./benchmarks/seed/initialize.ps1 -Project $project -Output "$evidence/seed" `
  -Seed p8-20261215 -Tenants 2 -Invoices 10000
```

Use a **new** P8 project with `-Tenants 10 -Invoices 100000` for L2, after stopping only the previously verified P8 API and PostgreSQL containers (no volume destruction). Leave accepted projects alone. The two original migrator tenants are bootstrap-only, not part of the measured tenant count. `initialize.ps1` backs up and restores the fictional source database under a different database name, verifies key counts and logs storage before/after. The bulk fixture generator uses the isolated bootstrap login (never the runtime API) and deterministic IDs. It leaves constraints, RLS and guards installed, walks draft → validated, and forces deferred payment evidence checks with each tenant's context before proceeding. Seed receipt fingerprints are fixture placeholders, not intended for API replay. Live writes use normal API receipts and audits.

Dataset: 60% of invoices in the first benchmark tenant; remaining invoices divided across other tenants. 200 distinct non-admin operator identities are members of benchmark tenants. Customers include active/inactive rows. Invoices span 900 calendar days from 2024, with 15% drafts, one to ten lines uniformly, and validated invoices distributed between unpaid, partial, and complete settlement (including two postings on a subset). Seed prices, quantities and VAT yield exact line amounts under the approved rounding policy. The denominator for storage estimates includes the resulting audit and idempotency history.

At 100,000 or more invoices, the fixture transaction builds a temporary-use audit lookup index to make deferred evidence verification practical and drops it before committing. The measured dataset retains no such index; the integrity check asserts its absence. This does not change the application schema or estimated API throughput.

## Run and inspect

Load the fictional Admin A seed password into the **process-only** `P8_OPERATOR_PASSWORD` variable (the fixture operators received this fictional hash at seed time but have separate identities/sessions). Set `DATASET_SEED` if different from the default. Use a new evidence subdirectory and distinct run ID per invocation.

```powershell
./benchmarks/monitoring/run.ps1 -Project $project -K6 $k6Path `
  -Output "$evidence/smoke" -RunId smoke -VUs 2 -Warm 0 -Seconds 60
./benchmarks/monitoring/run.ps1 -Project $project -K6 $k6Path `
  -Output "$evidence/l1-run1" -RunId l1r1 -VUs 20 -Warm 120 -Seconds 600
./benchmarks/monitoring/run.ps1 -Project $l2Project -K6 $k6Path `
  -Output "$evidence/l2-run1" -RunId l2r1 -Level L2 -VUs 50 -Warm 180 -Seconds 900
node benchmarks/monitoring/summarize.mjs $evidence
```

For an individual endpoint, add `-Mode` with one of `customerList`, `invoiceList`, `invoiceDetail`, `paymentHistory`, `paymentSummary`, `customerCreate`, `invoiceCreate`, `invoiceValidate`, or `paymentPost`. Required setup writes are tagged separately. `-TenantPool 1` concentrates the same workload on the largest tenant. `-ArrivalRate 5` uses the constant-arrival executor (use at most ten VUs, 60 seconds, and a separate run). Auth is excluded from workload timing and reported separately. Measured RPS is the count of measured API requests divided by the scheduled measurement window. Cohort auth is staggered so it does not change the application rate limit. `run.ps1` retains failed runs, checks before/after integrity and captures Docker/host/PostgreSQL samples about every 15–20 seconds. Sampling can miss short-lived locks and connection peaks.

For progression or spike, set `-Stages '10:90,50:60,10:90' -VUs 50 -Warm 180 -Seconds 240`. All 50 sessions warm up before the measurement; stages change how many authenticated VUs issue business operations, not how many simultaneously log in. For soak, use `-VUs 20 -Warm 120 -Seconds 1800`; optionally attach pinned `dotnet-counters` in the P8 API only for that separate run. For API outage recovery, set `P8_PROJECT` to the exact project and run `node benchmarks/verification/recovery.mjs` with no other benchmark process. That bounded check uses several authenticated readers, stops only the verified P8 API, and explicitly replays one lost-response payment with its original key.

If the native Windows process lifetime is unreliable, pass `-K6 grafana/k6@sha256:2072ea9eafa596532d9aee0cc0e0a50cfb0e7fb703981a46179af5f4f22c5ea4` (the pinned Linux image for 1.5.0) and `-SeedEnvironment $seedEnv` to run a detached generator alongside the API. This path joins only the P8 API network namespace and reaches its loopback socket directly; it does not traverse Windows port forwarding. Keep the two cohorts distinct in comparisons, and do not mix sustained results from the two paths as interchangeable. The generator receives a read-only mount of the restricted fictional seed file, not a password in its command line or container environment.

On P8 only, `pg_stat_statements` may be preloaded and the extension created before measurement. Reset only that project's statement statistics between comparisons. Run `monitoring/plans.sql` through guarded P8 `psql`; it uses read-only queries under the runtime RLS role. Run `node benchmarks/verification/financial.mjs` serially outside mixed workloads to check numbering and financial races; rerun `monitoring/integrity.sql` afterward.

Build `frontend` with `npm ci` and `npm run build`, then serve the output with `node benchmarks/browser/serve.mjs <dist>`. Run `measure.mjs` where Node resolves the locked frontend Playwright package (for example, copy the script into a disposable frontend staging directory). Set `OUTPUT_DIR`, `POC_CHROME_PATH`, and the process-only fixture credential. The browser uses a fresh desktop context on localhost; cache is cold on initial navigation and available during subsequent route changes.
