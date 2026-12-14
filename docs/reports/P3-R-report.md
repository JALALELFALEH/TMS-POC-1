# P3-R — Environment recovery and regression validation

**Decision: PASS.** On 2026-12-14, the new Windows machine reproduced the P0–P3 baseline: pinned restore and build, all P0 service regressions, **85/85 mandatory integration tests with no failures or skips**, both browser acceptance scripts, certificate-verified HTTPS, and verified database and Docker isolation. No acceptance check remains blocked.

Baseline: `main` at `dc6243f1b8a2ea84b5d6856e5d19cd71903cc837` in `C:\TMS-ERP\TMS-POC-1`, matching the local `origin/main` tracking ref.

## Toolchain and environment

| Component | Baseline | New machine |
|---|---|---|
| .NET and ASP.NET Core | SDK `10.0.405` with roll-forward disabled; container runtime `10.0.16` | Checksum-verified portable SDK `10.0.405`; ASP.NET Core and .NET runtimes `10.0.16`. No system .NET SDK found. |
| Node.js and npm | `22.23.5` and `10.9.9` | Both ran from the portable staging directory. The existing system Node `24.11.1` and npm `11.6.2` were left unchanged. |
| PowerShell and Git | PowerShell 7; binary-safe backups require 7.4 or later. Git has no exact pin. | Windows PowerShell `5.1.26100.10248`, checksum-verified portable PowerShell `7.6.0`, Git `2.53.0.windows.1`. |
| WSL, Docker Desktop Linux engine and Compose | Historically Engine `29.8.2`, Compose `5.6.0`; Docker Desktop itself is not pinned in Git. | WSL `3.0.5.0`, kernel `6.18.58.1-1`, default version 2. Docker Desktop `4.95.0.242831` installed per-user. Linux Engine `29.8.2` and Compose `5.6.0` verified on `desktop-linux`; its managed distro ran as WSL 2. |
| PostgreSQL | Digest-pinned `postgres:18.7-bookworm` in Compose, private Docker network only | The new P3-R container reported PostgreSQL `18.7` and healthy status. The unrelated Windows PostgreSQL `16.13` service was not used or changed. |
| Playwright | Package `1.65.0` from `package-lock.json`; historical run used local Chrome, with no browser version recorded. | Both browser acceptance scripts passed using the locked package and its portable Chrome for Testing `158.0.8127.18` (Chromium build `1254`). See the first P2 launch failure and rerun below. |

Reviewed the README, phase guides, `global.json`, package manifests and lockfiles, `backend/Dockerfile`, `docker-compose.yml`, `.env.example`, and the existing initialization and migrator code. Fresh bootstrap, migration, runtime, and five fictional seed passwords were staged in a restricted local directory outside the repository. No password was printed, tracked, or copied from the previous developer. The checkout's `.env` was not created.

## Test evidence

| Check | This machine | Historical evidence |
|---|---|---|
| Backend locked restore and build | PASS: solution and all three standalone test projects built; 0 warnings, 0 errors in each build. | Passed in prior phases. |
| Frontend install, lint, production build | PASS: `npm ci`, `npm run lint`, `npm run build` under Node `22.23.5` and npm `10.9.9`. | Passed in P3. |
| P0 health, outage, and recovery | PASS: pinned container build, direct/proxied health and status, sanitized readiness `503` on database outage, recovery, proxy `502` on API outage with PostgreSQL still healthy, and full stop/start with the same PostgreSQL system identifier and named volume. OpenAPI returned `200`. | P0 checks passed, including direct/proxied outage and recovery, in the prior P3 environment. |
| P1 tenancy | PASS: `MT01`–`MT20`, **20 passed, 0 failed, 0 skipped**, pinned Linux SDK VSTest `18.7.1`; `p1.trx`. | 20/20 passed in prior P3. |
| P2 access | PASS: `AU01`–`AU32`, **32 passed, 0 failed, 0 skipped**, pinned Linux SDK VSTest `18.7.1`; `p2.trx`. Native Windows discovery had been blocked by Application Control (`0x800711C7`); no Windows policy was changed. | 32/32 passed in prior P3. |
| P3 feature management | PASS: `FM01`–`FM33`, **33 passed, 0 failed, 0 skipped**, pinned Linux SDK VSTest `18.7.1`; `p3.trx`. This includes activation, revocation, dependencies, delegation, concurrent writes, and audit rollback and persistence. | 33/33 passed in prior P3. |
| Browser acceptance | PASS: P2 `access.e2e.mjs` verified sign-in, tenant selection, authorization denial, empty browser storage, logout and revoked-cookie replay. P3 `commercial.e2e.mjs` verified platform grants, configuration, dependencies, tenant limits, live revocation/reactivation and audit history. The first P2 invocation exited at browser launch without reaching its assertions; an unchanged rerun passed. The temporary P2 fixture membership was removed. | Passed in the prior phase reports. |
| HTTPS | PASS: committed `secure-cookie.mjs` validated TLS, Secure/HttpOnly/SameSite cookie attributes and Production isolation-route exclusion; Production configurable-action also returned `404`. Only the Node test process trusted the new local CA. | Passed in the prior phase reports. |
| Database and Docker isolation | PASS: project-prefixed networks and volumes; no PostgreSQL host port; API publications only on loopback; migration/runtime roles are not superuser and do not have `BYPASSRLS`; seven tenant tables have forced RLS. The pre-existing Windows PostgreSQL service and existing projects and volumes were untouched. | Private database network and role separation verified in prior phases. |

See the historical [P0](P0-B-report.md), [P1](P1-report.md), [P2](P2-report.md), and [P3](P3-report.md) reports. Restore, compilation, test discovery, and syntax checks are not substitutes for integration results.

**Integration total: 85/85 passed, 0 failed, 0 skipped.** The three TRX files were checked for a unique result for each sequential ID, not just for suite totals. AU28 and FM30 used real in-memory pre-restart fixtures and a restart of the isolated API with its original test key volume. P2 and P3 targeted `tmspro_poc01_p3_test`; P1 targeted `tmspro_poc01_p1_test`.

## Approved installation and operator handoff

The user approved installation of WSL 2 and Docker Desktop `4.95.0`. Preflight commands included `git status --short --branch`, `git rev-parse HEAD`, `wsl.exe --status`, the Windows administrator-token check, `Get-CimInstance` for the host and `LanmanServer`, `winget show --exact --id Docker.DockerDesktop --version 4.95.0 --source winget`, and HTTPS requests to Docker's versioned installer and checksum URLs.

- Host: Windows 11 Home Single Language `26H2` (build `26300`), x64, approximately 15.6 GiB RAM and 312 GiB free on `C:` at preflight. `LanmanServer` was running and set to Automatic. Windows detected a running hypervisor, but the processor CIM virtualization/SLAT flags did not independently confirm availability before WSL setup. The running Docker-managed WSL 2 distro later confirmed that the backend worked on this host. That local result is not a statement about Docker's support for every Windows edition or build.
- At initial preflight, WSL reported **not installed**, and Docker Desktop was absent from the per-user and all-users install directories. The shell is not elevated, so the operator handled WSL setup and the restart. After restart, `wsl.exe --version`, `wsl.exe --status`, and `wsl.exe --list --verbose` confirmed the versions above and no installed distribution. No restart was initiated by the agent, and no OS security control was changed.
- The official Docker Desktop `4.95.0` x64 installer (build `242831`) was downloaded to portable staging. Its SHA-256 matched both Docker's published checksum and the WinGet manifest: `73431db38491f770543880366228a23c993f84d1e8e045f56d83b8a98940cf76`. Authenticode reported `Valid` for `CN=Docker Inc, O=Docker Inc` with a DigiCert timestamp. The first local publisher check required a punctuation mark the certificate does not use and stopped before execution; the publisher check was corrected and the hash and signature were checked again immediately before the per-user installation attempt.
- The installer ran with `install --user --backend=wsl-2 --quiet`, exited `0`, and installed the expected Desktop version under `%LOCALAPPDATA%\Programs\DockerDesktop`. `docker --version` and `docker compose version --short` returned `29.8.2` and `5.6.0`. At the initial verification, Desktop was not running, `docker context ls` contained only `default`, and WSL listed no distributions. A local Desktop startup was requested separately; subscription terms were not accepted on behalf of the operator.
- Desktop registered its own `docker-desktop` distro as WSL version 2 and created the local `desktop-linux` context at `npipe:////./pipe/dockerDesktopLinuxEngine`. The initial startup timed out and the first Engine request found no socket. A subsequent startup logged `0x80040312` / `WSL_E_USER_VHD_ALREADY_ATTACHED` for Docker's own `docker_data.vhdx`, but `docker desktop start --timeout 90` completed and the Engine became available. No Ubuntu distro was installed and no VHD was deleted or detached manually.

### Installation instructions and verification commands

1. Open **PowerShell → Run as administrator** and run the [Microsoft WSL setup](https://learn.microsoft.com/en-us/windows/wsl/install) command below. Save your work and restart manually if requested; no restart is automatic in this procedure.

```powershell
wsl.exe --install --no-distribution
```

2. After setup and any required restart, verify that WSL is `2.1.5` or newer and its default version is `2`. A separate user Linux distribution is not required for Docker Desktop. If WSL fails to start, stop and record the error before installing Docker.

```powershell
wsl.exe --version
wsl.exe --status
wsl.exe --list --verbose
```

3. The [official Docker Desktop 4.95.0 x64 installer](https://desktop.docker.com/win/main/amd64/242831/Docker%20Desktop%20Installer.exe) has been verified and installed. If first launch displays subscription terms or prompts for elevation or restart, the operator must handle that prompt; do not reinstall Docker just to start it. No separate Windows PostgreSQL install is needed. For independent verification of the downloaded installer:

```powershell
$installer = Join-Path $env:LOCALAPPDATA 'Temp\opencode\tms-p3-r-dc6243f\Docker-Desktop-4.95.0-x64.exe'
Get-FileHash -LiteralPath $installer -Algorithm SHA256
Get-AuthenticodeSignature -LiteralPath $installer |
    Format-List Status, SignerCertificate
```

4. Start Docker Desktop and verify Linux mode. Docker Desktop `4.95.0` reproduced the historical Engine and Compose versions. The following checks were used to confirm the local Linux context, the Docker-managed WSL 2 distro, and the actual versions:

```powershell
wsl.exe --list --verbose
(Get-Item -LiteralPath (Join-Path $env:LOCALAPPDATA 'Programs\DockerDesktop\Docker Desktop.exe')).VersionInfo.ProductVersion
docker.exe context inspect desktop-linux --format '{{.Endpoints.docker.Host}}'
docker.exe --context desktop-linux version --format '{{.Server.Os}} {{.Server.Version}}'
docker.exe --context desktop-linux compose version --short
```

## Isolated infrastructure

Project `tms-pro-poc-01-p3r-dc6243f` was created on the explicit local `desktop-linux` context. Before startup, names for the project containers, image, networks and volumes were checked for conflicts. The API used a staging-only Compose override to build a dedicated `tms-pro-poc-01-p3r-dc6243f-api:local` tag. The dedicated `postgres-data` and `api-keys` volumes and `database` and `host-access` networks have the project prefix. PostgreSQL is attached only to the internal `database` network with no host port binding. The API is exposed only at `127.0.0.1:5180`. The committed image digests resolved and the pinned container build and startup passed.

The first `compose up --build --detach --wait` attempt stopped before creating resources because the new per-user Docker credential helper was not yet on the current shell's PATH. A process-local PATH adjustment to the official installation directory resolved that without changing system configuration.

An initial seed with the current migrator against the P2-only schema failed (`42703`, missing P3 `audit_log.FeatureCode`). The transaction left no seeded users. The recovery built the unmodified P2 migrator from `git archive 5e6725e5d616e2674ec0e7c4e275bcf684a28908` in temporary staging, seeded the existing isolated P2 database, saved a fresh fixture backup, restored it into the empty P3 test database, and applied the current P3 migration. No database or volume was reset. The P3 test database reported two tenants, five users, four definitions, seven forced-RLS tables, and neither superuser nor `BYPASSRLS` on migration and runtime roles.

The standalone browser-facing and HTTPS API containers initially had only the internal database network and did not publish their requested ports. They were connected to this same project's `host-access` network (matching the primary API pattern), then verified to publish only `127.0.0.1:5182` and `127.0.0.1:5183`. PostgreSQL remained private.

## Command evidence and reproducibility

The run used `dotnet restore --locked-mode`, `dotnet build --no-restore`, `dotnet publish --no-restore`, `npm ci`, `npm run lint`, and `npm run build`. Docker commands used `--context desktop-linux` and checked the local named pipe. The scoped Compose invocation used `--project-name tms-pro-poc-01-p3r-dc6243f` with the committed Compose file plus the staging override. It validated `config --format json` without printing resolved credentials, then ran `up --build --detach --wait`, and used `docker stop` on verified project container IDs and `compose start --wait` during P0. Database operations used scoped `docker exec`, `psql`, `pg_dump -Fc`, `pg_restore --exit-on-error --single-transaction`, and the committed migrators. The integration invocation used the pinned SDK container with `dotnet vstest /app/<suite>.dll /TestAdapterPath:/app /ResultsDirectory:/results /Logger:trx`; detailed TRX files and recovery scripts are in the local P3-R staging directory, not in Git.

For a fresh repeat, create a new isolated project and databases rather than reusing names or resetting volumes. Seed at P2 with the P2 migrator before upgrading the restored copy to P3; the P3 migration grants the POC action permission to existing fixture roles. Keep the database on its private network and give each diagnostic API a distinct key volume. The previous developer's secret files and backup are not required. See the [P3 operations guide](../architecture/p3-operations.md) for API aliases and restart-fixture requirements.

This is local POC verification, not a production security sign-off. Loopback HTTP is intentionally allowed only for the Development fixture. The certificate is short-lived and trusted only by its test process; no system trust or TLS policy was altered. The existing application uses local key volumes and process-local throttling; this run adds no production security capabilities.

## Repository and data status

This report is the only file included in the local documentation checkpoint; application code, configuration, and dependencies were unchanged. Nothing was pushed. No sibling project, pre-existing database, or pre-existing volume was used or modified. The isolated stack was left running with the status page on `http://127.0.0.1:5173/#/status` and the main API on `http://127.0.0.1:5180`. No P4 or P5 work was started.
