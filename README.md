# TMS-PRO POC-01

Run the local status page to check that the ASP.NET Core API can reach its dedicated PostgreSQL database. This proof of concept contains only the technical foundation.

## Before you begin

Install or obtain approved access to .NET SDK `10.0.405`, Node.js `22.23.5` (with npm `10.9.9`), Git, PowerShell 7, and Docker Desktop with its Linux engine and Docker Compose. Start Docker Desktop. Ports `5173` and `5180` must be free on `127.0.0.1`.

On Windows, run these commands from the project root to verify the local tools:

```powershell
dotnet.exe --version
node.exe --version
npm.cmd --version
git.exe --version
docker.exe --context desktop-linux version --format '{{.Server.Os}} {{.Server.Version}}'
docker.exe --context desktop-linux compose version
```

The Docker server operating system should be `linux`. Use this dedicated project only with the local Docker Desktop engine.

## Configure local credentials

On the first run, confirm that no other POC uses the `tms-pro-poc-01` Compose project name or its volume. Use three distinct local passwords in `.env`, following the keys in [.env.example](.env.example). You can create the file without displaying its values by running this from the project root:

```powershell
git.exe check-ignore -- .env
if ($LASTEXITCODE -ne 0) { throw '.env is not ignored' }

$lines = foreach ($role in 'BOOTSTRAP', 'MIGRATION', 'RUNTIME') {
    $secret = [Convert]::ToHexString(
        [Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    "POC_DB_${role}_PASSWORD=$secret"
}
$stream = [IO.File]::Open((Join-Path $PWD.Path '.env'), [IO.FileMode]::CreateNew)
$writer = [IO.StreamWriter]::new($stream)
try { $writer.WriteLine($lines -join "`n") } finally { $writer.Dispose() }
```

The command refuses to overwrite an existing `.env`. Keep this file for subsequent runs with the same volume. Do not export different values for the same `POC_DB_*` variables into the launch shell: shell values take precedence over the file.

## Build and start

1. From the project root, restore the locked dependencies and build the backend:

   ```powershell
   dotnet.exe restore backend/TmsPro.slnx --locked-mode
   dotnet.exe build backend/TmsPro.slnx --no-restore
   ```

2. From the project root, validate the Compose file and start PostgreSQL and the API:

   ```powershell
   docker.exe --context desktop-linux compose --env-file .env config --quiet
   docker.exe --context desktop-linux compose --env-file .env up --build --detach --wait
   ```

3. In a separate terminal, install the locked frontend dependencies, lint, build, and start Vite:

   ```powershell
   Set-Location frontend
   npm.cmd ci
   npm.cmd run lint
   npm.cmd run build
   npm.cmd run dev
   ```

4. Open [the local status page](http://127.0.0.1:5173). Both services should show **Available** after the database initializes. From the project root, you can also check the API directly:

   ```powershell
   curl.exe -i http://127.0.0.1:5180/health/live
   curl.exe -i http://127.0.0.1:5180/health/ready
   curl.exe -i http://127.0.0.1:5180/api/v1/system/status
   curl.exe -i http://127.0.0.1:5180/openapi/v1.json
   ```

PostgreSQL is reachable only inside Compose. Vite forwards browser requests for `/api` and `/health` to the loopback API.

## Stop or restart the environment

Stop Vite in its terminal with `Ctrl+C`. From the project root, stop the containers while keeping the database volume:

```powershell
docker.exe --context desktop-linux compose --env-file .env down
```

To reuse the same database, repeat the Compose `up` and Vite `dev` commands. Keep the volume and the matching `.env` together.

## Troubleshoot

| Symptom | What to check |
|---|---|
| Docker reports a connection failure | Start Docker Desktop and verify that the `desktop-linux` context points to the local engine. |
| Vite cannot bind to `5173`, or Docker cannot publish `5180` | Check for a listener and Windows TCP exclusions on the required port. |
| Backend available, PostgreSQL unavailable | Check `docker.exe --context desktop-linux compose --env-file .env ps`. Confirm the database is healthy and `.env` matches the role passwords initialized in the persistent volume. Select **Retry connection** after recovery. |
| Backend unavailable, PostgreSQL unknown | Check the API container and call `http://127.0.0.1:5180/health/live` directly. Select **Retry connection** when the API responds. |
| Compose requires a missing variable | Populate the corresponding `.env` key and run `compose config --quiet`. The quiet form validates without displaying resolved secret values. |

See the [architecture overview](docs/architecture/overview.md), [architecture decisions](docs/decisions/), [dependency versions and image pins](docs/architecture/dependencies.md), and [P0-B verification report](docs/reports/P0-B-report.md).

P1 adds an explicitly applied migration for the tenant isolation foundation. See [P1 migration and verification](docs/architecture/p1-operations.md) and the [P1 report](docs/reports/P1-report.md). The local status page and P0 health endpoints do not require tenant context.

For P2, use [authentication and tenancy operations](docs/architecture/p2-operations.md) before starting the updated API. Open `http://127.0.0.1:5173/#/login` to sign in or `http://127.0.0.1:5173/#/status` for the connectivity page. See the [P2 verification report](docs/reports/P2-report.md).

For P3, see [commercial control-plane operations](docs/architecture/p3-operations.md) before deploying the updated API. Platform administrators use `http://127.0.0.1:5173/#/platform`. See the [P3 verification report](docs/reports/P3-report.md).
