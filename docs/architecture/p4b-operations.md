# Run and verify P4-B locally

Use a dedicated P4-B project for migrations and tests. The existing P3-R and P4-A services and volumes stay available while you verify the invoice engine. Use only fictional test data and the restricted runtime login for the API.

## Back up and restore

1. Confirm that the Docker context you select is the local Linux engine. Identify the exact original POC PostgreSQL container and the isolated P4-B project.
2. Export the POC database using `pg_dump -Fc`. Write the archive to an ignored local directory using a binary-safe shell. Record its SHA-256.
3. In the isolated project, create a separate restore database and restore the archive with `pg_restore --exit-on-error --single-transaction`. Verify tenant and user counts, feature definitions, migration history and the forced-RLS tables against the source.
4. Restore a separate copy named `tmspro_poc01_p4b_test` for invoice tests. Use the migration identity to apply the versioned migrations there. Do not give the API the migration or bootstrap password. The API does not migrate at startup.

See [P4-A operations](customer-management.md#migration-and-regression-procedure) for the existing fixture aliases and role setup. The destination PostgreSQL service must have no published host port.

Publish the migrator from the repository root. Then run it once on the network of the isolated database, with `POC_DB_MIGRATION_PASSWORD` supplied from local secret storage. Replace `P4B_DATABASE_NETWORK` with that project's private database network:

```powershell
dotnet restore backend/TmsPro.slnx --locked-mode
dotnet publish backend/tools/TmsPro.Migrator -c Release --no-restore `
  -o .git/p4b/invoice-migrator
$app = Join-Path $PWD '.git/p4b/invoice-migrator'
docker --context desktop-linux run --rm --pull never `
  --network P4B_DATABASE_NETWORK `
  --mount "type=bind,source=$app,target=/app,readonly" `
  -e POC_DB_MIGRATION_PASSWORD mcr.microsoft.com/dotnet/aspnet:10.0.16 `
  dotnet /app/TmsPro.Migrator.dll tmspro_poc01_p4b_test
```

Confirm `20261214190241_InvoiceEngine` appears in `tmspro."__IdentityMigrationsHistory"`. Start the Development API with `PocDatabase__Name=tmspro_poc01_p4b_test`, the private alias `p4b-api`, a dedicated Data Protection key volume, and only `PocDatabase__RuntimePassword`. Use the existing Development-only loopback cookie settings for HTTP fixtures.

## Build and run tests

Use the pinned SDK `10.0.405` and the existing package locks. When Windows Application Control blocks a test or scaffolding executable, use the pinned Linux SDK container instead. Do not change Windows security policy.

Build and run the existing test suites separately in this order: tenancy, access, feature management, and customers. Provide matching credentials for fixtures in the isolated project. Use separate fixture databases and run the suites serially. Capture new TRX reports and inspect the result of each test ID. The historical reports describe setup for the [access suites](p2-operations.md), [feature suite](p3-operations.md), and [customer suite](customer-management.md#migration-and-regression-procedure).

Run the financial calculation unit tests independently of the invoice integration tests. The invoice integration tests require an authenticated HTTP API and real PostgreSQL. Keep output under a local ignored directory; do not publish credential files or backup archives.

For the invoice test assemblies, restore locked packages and build to separate directories:

```powershell
$testRoot = 'backend/tests'
$unit = "$testRoot/TmsPro.Invoicing.UnitTests"
$integration = "$testRoot/TmsPro.Invoicing.IntegrationTests"
dotnet restore $unit --locked-mode
dotnet restore $integration --locked-mode
dotnet build $unit --no-restore -c Release -o .git/p4b/unit
dotnet build $integration --no-restore -c Release -o .git/p4b/iv
```

Mount the output directories separately under `/app` in the pinned SDK container. Run `dotnet vstest /app/TmsPro.Invoicing.UnitTests.dll /TestAdapterPath:/app /Logger:trx` for the pure calculation and contract tests. Use the same command with `TmsPro.Invoicing.IntegrationTests.dll` on the private database network for HTTP tests. Supply `POC_DB_RUNTIME_PASSWORD`, `POC_DB_MIGRATION_PASSWORD`, and existing fictional fixture passwords from the local fixture file. Do not add either database login to the test image.

The integration runner also needs actual restart and outage evidence:

1. For IV48, validate a dated 2088 fixture and capture `POC_IV_RESTART_ID`, `POC_IV_RESTART_NUMBER`, `POC_IV_RESTART_COUNTER` and `POC_IV_RESTART_COOKIE` before restarting only the isolated invoice API with its original key volume.
2. For IV49, create a dedicated 2089 draft and capture `POC_IV_OUTAGE_ID`, `POC_IV_OUTAGE_COUNTER`, and a fresh `POC_IV_OUTAGE_KEY`. Install a fixture-only PostgreSQL trigger using the migration role to hold that invoice's finalizing update after counter allocation. Start validation and confirm the runtime session reached the trigger. Stop only the isolated P4-B PostgreSQL container. Record the actual validation HTTP status in `POC_IV_OUTAGE_HTTP`, verify health behavior, restart the same container, and remove the fixture trigger before running the suite. The test verifies rollback and a same-key retry.

In the verification workspace, `.git/p4b/run-invoices.ps1` coordinates both probes and the test invocation. It retains cookies only in process memory and writes TRX files under `.git/p4b/invoice-results`.

Use a separate project for the post-change regression pass if the invoice stack must stay running. The verification workspace used `tms-pro-poc-01-p4b-regression`, with its own Docker network and named volumes, fresh fixture databases restored from the verified backup, and the same API image and invoice migration. Run the P1, P2 and P3 suites before the customer suite. Stop the unused P2/P3 fixture APIs before the customer suite so idle connections in those process pools do not exhaust PostgreSQL connection slots.

## Recover after a local database outage

The application database pool is bounded to 12 connections per API process with five-second connect and command timeouts. The readiness probe retains its own two-second query deadline and three-second outer timeout. The authenticated isolation-record endpoint uses the access transaction for both authorization and the records context. This avoids reserving a second connection while the first is checked out.

Expect liveness and system status to stay available and readiness to return a sanitized `503` during a database outage. After restarting the same isolated database container, wait for ready `200` before testing authenticated requests. A process surviving the outage can still have stale pooled connections. In P4-A, the first post-outage customer suite encountered an authenticated-request `500` with PostgreSQL code `57P01`; a restart of only the affected fixture API retired its stale pool. Preserve this distinction between a healthy readiness probe and recovery of an individual request.

Do not retry financial writes blindly. Use the [idempotency recovery rules](financial-idempotency.md) to distinguish failure before commit from an uncertain commit response. Do not stop the original POC stack for an outage test.
