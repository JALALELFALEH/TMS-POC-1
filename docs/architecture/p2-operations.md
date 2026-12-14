# Run and verify P2 locally

Use only the local `desktop-linux` Compose engine and the dedicated POC databases. The primary database is `tmspro_poc01`; destructive test actions target only `tmspro_poc01_p2_test`. The frontend remains on `127.0.0.1:5173`; `/#/status` is the P0 page.

## Back up, migrate, and seed

1. Use the [P1 backup procedure](p1-operations.md#back-up-the-database) to make a new custom-format archive under `.git/p2`. Restore it with `pg_restore --exit-on-error --single-transaction` into a **new** `tmspro_poc01_p2_test` database. Verify the P1 migration, two tenant seeds, table ownership, and forced RLS. Keep the primary volume intact.
2. Build the migrator and API using the pinned versions:

   ```powershell
   dotnet.exe restore backend/TmsPro.slnx --locked-mode
   dotnet.exe publish backend/tools/TmsPro.Migrator -c Release --no-restore `
     -o .git/p2/migrator
   docker.exe --context desktop-linux build -f backend/Dockerfile `
     -t tms-pro-poc-01-api:p2-local backend
   ```

3. Create `.git/p2/seeds.env` once, outside the work tree. Generate distinct, strong passwords; use these names without ever printing the values:

   | Variable | Fictional account |
   |---|---|
   | `POC_SEED_PLATFORM_PASSWORD` | `platform@example.test` |
   | `POC_SEED_ADMIN_A_PASSWORD` | `admin-a@example.test` |
   | `POC_SEED_ACCOUNTANT_A_PASSWORD` | `accountant-a@example.test` |
   | `POC_SEED_ADMIN_B_PASSWORD` | `admin-b@example.test` |
   | `POC_SEED_EMPLOYEE_B_PASSWORD` | `employee-b@example.test` |

   You can generate the file in PowerShell without displaying it:

   ```powershell
   $seed = Join-Path $PWD.Path '.git/p2/seeds.env'
   if (Test-Path $seed) { throw 'Seed file already exists.' }
   $lines = foreach ($name in 'PLATFORM','ADMIN_A','ACCOUNTANT_A','ADMIN_B','EMPLOYEE_B') {
       $bytes = [Security.Cryptography.RandomNumberGenerator]::GetBytes(24)
       "POC_SEED_${name}_PASSWORD=Aa1!$([Convert]::ToHexString($bytes))"
   }
   [IO.File]::WriteAllLines($seed, @($lines))
   ```

4. Pass the existing migration credential to the one-off process by environment variable name as in [the P1 migration instructions](p1-operations.md#apply-the-migration). Start with the isolated test database. This command expects `POC_DB_MIGRATION_PASSWORD` set only in the shell running it:

   ```powershell
   $out = Join-Path $PWD.Path '.git/p2/migrator'
   docker.exe --context desktop-linux run --rm --pull never `
     --network tms-pro-poc-01_database `
     --mount "type=bind,source=$out,target=/app,readonly" `
     --env-file .git/p2/seeds.env -e POC_DB_MIGRATION_PASSWORD `
     mcr.microsoft.com/dotnet/aspnet:10.0.16 `
     dotnet /app/TmsPro.Migrator.dll tmspro_poc01_p2_test seed
   ```

   The tool applies EF migrations with the migration identity, including `20261214135043_IdentityAndAccess`, and seeds only when the final argument is `seed`. Existing seed passwords and memberships are not reset. Clear the migration variable after the command. After verification, repeat with `tmspro_poc01` for the primary POC. Do not put seed or migration secrets in API Compose settings.

5. Tag the verified image as `tms-pro-poc-01-api:local` and update only the API container:

   ```powershell
   docker.exe --context desktop-linux image tag `
     tms-pro-poc-01-api:p2-local tms-pro-poc-01-api:local
   docker.exe --context desktop-linux compose --env-file .env `
     up --no-build --pull never --no-deps --detach api
   ```

## Verify the isolated deployment

Use the P2 API image with `ASPNETCORE_ENVIRONMENT=Development`, `PocDatabase__Name=tmspro_poc01_p2_test`, `PocAuth__AllowDevelopmentHttp=true`, and `PocAuth__EnableIsolationEndpoints=true`. On the database network, give the test API alias `p2-api`. Publish it on host loopback port `5182` for Playwright. Use a **separate** key volume mounted at `/var/lib/tmspro/keys`, with `PocAuth__KeyDirectory` set to that path. The API receives only `PocDatabase__RuntimePassword`. Keep the main API and its key volume separate.

Use a second isolated API with alias `p2-rate` and `PocAuth__LoginAttemptsPerMinute=5` for AU21. For the main test API only, a higher Development limit (200) lets the full suite run without consuming its entire allowance while exercising unrelated authentication cases. The primary Compose API uses the default limit of 20 requests per minute per source IP.

Build `backend/tests/TmsPro.Access.IntegrationTests` into a local output directory and run `dotnet vstest` inside the existing pinned .NET SDK container attached to the private database network. Pass the fictional seed env file and the runtime and migration credentials to the **test runner only**; fixtures are scoped to the hard-coded P2 test database. Before running, sign in through loopback on port `5182`, retain the cookie in process memory, restart that API container with the same key volume, and pass the cookie header to the runner as `POC_RESTART_COOKIE` for AU28. Do not write it to an artifact or print it.

For Playwright, temporarily give Accountant A an active fixture membership in B **without granting a B record permission**, on the isolated test database only. Run Vite from `frontend` with `TMS_POC_TEST_PROXY=1` and `npm run dev -- --bypass-lock`; this puts the same-origin proxy at `127.0.0.1:5174` instead of the normal `5173`. Set `POC_CHROME_PATH` to a local Chrome executable and supply `POC_SEED_ACCOUNTANT_A_PASSWORD` in the Playwright process environment. Run `node tests/access.e2e.mjs` from `frontend` and remove the temporary membership afterwards.

See the [P2 report](../reports/P2-report.md) for measured results, [authentication](authentication.md) for cookie behavior, and [authorization](authorization.md) for the role and tenant model.
