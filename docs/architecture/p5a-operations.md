# Run the isolated P5-A payment fixture

Use these instructions to reproduce the local backend validation with fictional data. Run PowerShell 7 from the repository root. Use the pinned SDK, Docker Desktop `desktop-linux`, local NuGet cache, and the same local bootstrap, migration, runtime, and seed credentials as the source fixture. Keep archives, credentials, and test outputs outside Git.

## Prepare a fresh project

1. Confirm the project name `tms-pro-poc-01-p5a` and ports `5580`, `5581`, `5582`, and `5591` are free. If the project already exists, preserve it and use the restart procedure instead. Reserve `5581` for payments, `5580` for invoice and browser regression, `5582` for prior-suite setup, and `5591` for the browser proxy.
2. Back up the P4-C fixture and restore a new copy. In PowerShell 7.4 or later, native stdout redirection preserves the binary dump. Use these commands only for initial setup:

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$d = @('--context','desktop-linux')
$p = 'tms-pro-poc-01-p5a'
$pg = "$p-postgres-1"
$db = 'tmspro_poc01_p5a_test'
New-Item -ItemType Directory .git/p5a
docker @d exec tms-pro-poc-01-p4c-postgres-1 pg_dump -Fc `
  -U tmspro_poc_bootstrap tmspro_poc01_p4b_test > .git/p5a/before.dump
Get-FileHash .git/p5a/before.dump
docker @d compose -p $p --env-file .env up -d --wait --no-deps --pull never postgres
docker @d cp .git/p5a/before.dump "${pg}:/tmp/base"
docker @d exec $pg createdb -U tmspro_poc_bootstrap -O tmspro_poc_migration $db
docker @d exec $pg pg_restore --exit-on-error --single-transaction `
  -U tmspro_poc_bootstrap -d $db /tmp/base
docker @d exec $pg psql -U tmspro_poc_bootstrap -d $db -c `
  "REVOKE ALL ON DATABASE $db FROM PUBLIC; GRANT CONNECT ON DATABASE $db TO tmspro_poc_migration,tmspro_poc_runtime; REVOKE CREATE ON SCHEMA public FROM PUBLIC;"
```

3. Compare tenant, user, feature, customer, invoice, and line counts, migration IDs, and forced-RLS tables with the source. Compare ordered invoice, line, and receipt contents. Confirm PostgreSQL has no published port.
4. Load `POC_DB_MIGRATION_PASSWORD` and `POC_DB_RUNTIME_PASSWORD` in the current process from ignored local secrets. Supply only the runtime credential to the API. Build and migrate explicitly:

```powershell
dotnet restore backend/TmsPro.slnx --locked-mode
dotnet build backend/TmsPro.slnx -c Release --no-restore
dotnet publish backend/tools/TmsPro.Migrator -c Release --no-build -o .git/p5a/migrator
$migrator = Join-Path $PWD '.git/p5a/migrator'
docker @d run --rm --pull never --network "${p}_database" `
  --mount "type=bind,source=$migrator,target=/app,readonly" `
  -e POC_DB_MIGRATION_PASSWORD mcr.microsoft.com/dotnet/aspnet:10.0.16 `
  dotnet /app/TmsPro.Migrator.dll $db
```

5. Confirm `20261215075045_PaymentEngine` in `tmspro."__IdentityMigrationsHistory"`. Build `tms-pro-poc-01-api:p5a-post` using `backend/Dockerfile` with `backend` as context. For an offline build, publish `backend/src/TmsPro.Api` with `-c Release --no-build -o .git/p5a/app` and use the Dockerfile's pinned runtime stage with `COPY . .` from that publish directory. Retain the non-root user and key-directory ownership.
6. Create the isolated API and connect it to the private network:

```powershell
$api = "$p-engine-post"
$env:PocDatabase__RuntimePassword = $env:POC_DB_RUNTIME_PASSWORD
docker @d network create "${p}_host"
docker @d create --name $api --network "${p}_host" -p 127.0.0.1:5581:8080 `
  -e PocDatabase__RuntimePassword -e ASPNETCORE_ENVIRONMENT=Development `
  -e "PocDatabase__Name=$db" -e PocAuth__AllowDevelopmentHttp=true `
  -e PocAuth__EnableIsolationEndpoints=true -e PocFeatures__EnablePocAction=true `
  -e PocAuth__LoginAttemptsPerMinute=200 -e PocAuth__KeyDirectory=/var/lib/tmspro/keys `
  --mount "type=volume,source=$api-keys,target=/var/lib/tmspro/keys" `
  tms-pro-poc-01-api:p5a-post
docker @d network connect --alias p5a-api "${p}_database" $api
docker @d start $api
```

## Restart the existing fixture

Start the existing containers without recreating them:

```powershell
docker --context desktop-linux start tms-pro-poc-01-p5a-postgres-1
docker --context desktop-linux start tms-pro-poc-01-p5a-engine-post
Invoke-RestMethod http://127.0.0.1:5581/health/ready -NoProxy
```

Confirm `healthy` and inspect `http://127.0.0.1:5581/openapi/v1.json`. These Development overrides are fixture-specific. No payment UI is required.

## Verify the payment engine

Use a new results directory per run. The integration runner needs the seed file containing the matching fictional `POC_SEED_*_PASSWORD` variables, and the two database password variables in process memory. It targets only the named P5-A test project. Stop other fixture APIs on this project before the run: it restarts the API and interrupts PostgreSQL during two concurrent transactions. Use a dedicated test database because the suite creates fictional users and financial history, changes tenant grants, and installs temporary failure triggers.

```powershell
$tests = 'backend/tests/TmsPro.Payments'
dotnet restore "$tests.UnitTests" --locked-mode
dotnet build "$tests.UnitTests" -c Release --no-restore -o .git/p5a/pu
dotnet restore "$tests.IntegrationTests" --locked-mode
dotnet build "$tests.IntegrationTests" -c Release --no-restore -o .git/p5a/py
$unit = Join-Path $PWD '.git/p5a/pu'
docker --context desktop-linux run --rm --pull never `
  --mount "type=bind,source=$unit,target=/app,readonly" `
  mcr.microsoft.com/dotnet/sdk:10.0.405 dotnet vstest `
  /app/TmsPro.Payments.UnitTests.dll /TestAdapterPath:/app
& "$tests.IntegrationTests/run-payments.ps1" -SeedFile .git/p2/seeds.env `
  -AssemblyDirectory .git/p5a/py -ResultsDirectory .git/p5a/payment-results
```

Confirm that both `PgSleep` waits occur after payment insertion. During the outage, expect liveness `200`, readiness `503`, and system status `200`. Check the same database identifier and volume after restart. If readiness succeeds but authenticated reads encounter stale connections, preserve the response and restart only the isolated API before continuing. Inspect the TRX for every PY case, including the same-key recovery. A `500` alone doesn't establish rollback.

## Run regressions

Follow [P4-B fixture operations](p4b-operations.md) with the P5-A project and image. Restore the invoice fixture as `tmspro_poc01_p4b_test` from the P4-C archive, the P1 test database from the pre-P2 archive, and the P3 and P4-A test databases from the verified pre-P4-B archive. Keep those names because the suites enforce them. Migrate the identity-enabled copies explicitly. Use only the P5-A network for the private suite aliases. Run the original unit and invoice tests first, then [P4-C Playwright](p4c-operations.md), then tenancy, access, features, and customers. Stop the access, rate-limit, and production fixture APIs before customer tests.

For the browser run, use a temporary frontend copy outside `.git`. In that copy only, point the P4-C Vite profile to `5580` and use `5591` for the UI. Adapt the browser runner's two ports and Docker names to the same project and invoice API. Leave assertions and cookie names intact. Use a separate clean copy for `npm.cmd ci`, `npm.cmd run lint -- --deny-warnings`, and `npm.cmd run build`.
