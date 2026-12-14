# Phase P0-B verification report

**Final Phase P0 status: PASS.** All required checks passed on the final build. The API, PostgreSQL, and Vite were left running after the full restart test.

**Verification date:** 2026-12-14  
**Workspace:** `C:\Users\DELL\Desktop\TMS-PRO-POC-01`

## Preflight and implementation

The authorized workspace was empty, had no enclosing Git worktree, and neither it nor its parent paths were reparse points. The local `desktop-linux` context served Docker Engine `29.8.2`; Compose `5.6.0`, .NET SDK `10.0.405`, Node `22.23.5`, npm `10.9.9`, and Git `2.51.1.windows.1` were operational. Ports `5173` and `5180` had no listener or Windows exclusion. No matching POC containers, volumes, or networks existed.

| Location | Implementation |
|---|---|
| `backend/src/TmsPro.Api/` | REST endpoints, Problem Details, JSON logging, Development OpenAPI, and bounded readiness. |
| `backend/src/TmsPro.Infrastructure/` | EF Core context and restricted Npgsql data source. |
| `backend/src/TmsPro.Modules/`, `backend/tests/`, `benchmarks/` | Reserved project and directories for later work. |
| `frontend/` | React status page, Vite proxy, TypeScript configuration, Oxlint, and npm lock file. |
| `database/init/`, `docker-compose.yml`, `backend/Dockerfile` | Database initialization, private network, persistent volume, and the API build and runtime image. |
| `.env.example`, `.gitignore`, `.gitattributes`, `global.json`, `README.md`, `docs/` | Local configuration template, Git settings, toolchain pin, operating instructions, and architecture and verification records. |

The [dependency record](../architecture/dependencies.md) lists the resolved versions and pulled image digests. The NuGet and npm lock files record the full dependency graphs. The final local API image ID was `sha256:413f0464ff0543bacfbc030e46c39affd0aee6763eab01134bbb99b307a7aed0`; its Linux/amd64 manifest digest was `sha256:80311e310fadfb167186045e0ca686ce1dce6bbeb2df3a4ab2ef9e4a772f9801`. The running image reported `Microsoft.AspNetCore.App 10.0.16` and `Microsoft.NETCore.App 10.0.16`.

## Local endpoints

| Service | Address |
|---|---|
| React status page | `http://127.0.0.1:5173/` |
| ASP.NET Core | `http://127.0.0.1:5180/` |
| Development OpenAPI | `http://127.0.0.1:5180/openapi/v1.json` |
| PostgreSQL | `postgres:5432/tmspro_poc01` on the internal Compose network |

## Verification results

| Check | Result | Evidence |
|---|---|---|
| Backend dependency restore | PASS | Locked NuGet restore succeeded on the host and inside the Docker build. |
| Backend build | PASS | Host build completed with zero warnings and zero errors. The container Release publish succeeded. |
| Frontend dependency installation | PASS | `npm ci` installed the locked graph. |
| Frontend lint | PASS | Oxlint checked three source and configuration files with zero diagnostics. |
| Frontend production build | PASS | TypeScript compilation and the Vite build completed successfully. |
| Compose configuration | PASS | `config --quiet` succeeded. |
| Container startup and database connectivity | PASS | API running, PostgreSQL healthy, readiness `200`. PostgreSQL session metadata confirmed the API connected as `tmspro_poc_runtime`. |
| Direct REST endpoints | PASS | All three endpoints returned `200` with expected payloads in the healthy state. Development OpenAPI described all three routes, including readiness `503`. An unknown route returned `404` with `application/problem+json`. |
| Vite proxy and browser | PASS | All three routes returned `200` through Vite while healthy. The browser rendered both services as **Available**. Clicking **Retry connection** showed the loading state and fetched new results. |
| PostgreSQL outage | PASS | Stopping PostgreSQL kept liveness and system status at `200`. Readiness returned `503` with only `{"status":"unhealthy"}` in about 3.06 s directly and 3.01 s through Vite. The browser displayed backend **Available**, PostgreSQL **Unavailable**. |
| PostgreSQL recovery | PASS | Starting only PostgreSQL restored direct and proxied readiness to `200`. Browser retry restored both status badges to **Available**. |
| Backend outage | PASS | Stopping the API produced Vite `502` while PostgreSQL stayed healthy. Browser retry displayed backend **Unavailable**, PostgreSQL **Unknown**. |
| Full environment restart | PASS | Stopped Vite, ran Compose `down` and `up`, and restarted Vite. All direct and proxied checks returned `200`; both browser status badges returned to **Available**. |
| Persistent volume reuse | PASS | The PostgreSQL container ID changed. The `tms-pro-poc-01_postgres-data` volume persisted through shutdown, and the recreated container mounted it and reported the same PostgreSQL system identifier. |
| Loopback and PostgreSQL port isolation | PASS | Vite listened only on `127.0.0.1:5173`, the API published only `127.0.0.1:5180`, and PostgreSQL had no host port bindings and joined only the internal database network. |
| Database role separation | PASS | The bootstrap role is separate. Authenticated migration and runtime checks confirmed that migration owns the application schema and runtime has usage without create privileges. Runtime lacks superuser, role creation, database creation, temporary table, and default `postgres` database connection privileges. Only the runtime credential is passed to the API. |
| Secrets and database scope | PASS | `.env` is ignored and absent from the Git index. The three passwords are distinct and absent from final service logs. PostgreSQL uses SCRAM password encryption. The application and public schemas contain no tables. No prior project or database was accessed. |

## Implementation decisions and deviations

- Kept and pinned the TypeScript/React Oxlint setup. Added locked NuGet restore and digest pins to reproduce the verified environment.
- The first outage check exposed a Docker DNS delay of about eight seconds. The readiness check now enforces a three-second application deadline and shares any still-running driver probe, so concurrent requests do not start another lookup while the previous one is outstanding.
- The installed SDK's first-run process generated a local ASP.NET development certificate. No trust command or Windows security policy change was made; P0 uses loopback HTTP.

**Remaining blockers:** None for P0. The services are for local development. Phase P1 was not started.
