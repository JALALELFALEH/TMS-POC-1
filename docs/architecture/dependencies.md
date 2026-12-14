# P0 dependency versions

Use [global.json](../../global.json) to select the .NET SDK. The [NuGet lock files](../../backend/src/) record the resolved versions and content hashes for each project. The [npm lock file](../../frontend/package-lock.json) records the full resolved frontend dependency graph, including platform-specific optional packages. Use locked restore and `npm ci` to reproduce these versions.

| Component | Version |
|---|---|
| .NET SDK | `10.0.405` |
| .NET and ASP.NET Core container runtime | `10.0.16` |
| ASP.NET Core OpenAPI | `10.0.16` |
| Microsoft.OpenApi (transitive) | `2.13.0` |
| EF Core, EF Core Abstractions, and EF Core Analyzers | `10.0.16` |
| EF Core Relational (transitive) | `10.0.15` |
| Microsoft.Extensions.Configuration.Abstractions (transitive) | `10.0.15` |
| Microsoft.Extensions caching, dependency injection, logging, options, and primitives packages (transitive) | `10.0.16` |
| Npgsql EF Core provider and Npgsql driver | `10.0.4` |
| PostgreSQL | `18.7`, Debian Bookworm image |
| React and React DOM | `19.3.1` |
| TypeScript | `7.0.2` |
| Vite and Vite React plugin | `8.4.3` and `6.3.1` |
| Node, React, and React DOM type declarations | `22.20.8`, `19.3.3`, and `19.3.0` |
| Oxlint | `1.97.0` |
| create-vite scaffolder (initialization only) | `9.4.1` |
| Node.js and npm used for verification | `22.23.5` and `10.9.9` |
| Git used for verification | `2.51.1.windows.1` |
| Docker Engine and Docker Compose used for verification | `29.8.2` and `5.6.0` |

Npgsql EF Core `10.0.4` accepts EF Core and EF Core Relational from `10.0.15` up to, but excluding, `11.0.0`. The selected Vite release accepts Node `22.12.0` and later on the Node 22 line.

## Image pins

These multi-platform image digests are pinned in [the API Dockerfile](../../backend/Dockerfile) and [the Compose file](../../docker-compose.yml). The locally built API image ID is recorded in the [verification report](../reports/P0-B-report.md).

| Image | Digest |
|---|---|
| `mcr.microsoft.com/dotnet/sdk:10.0.405` | `sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd` |
| `mcr.microsoft.com/dotnet/aspnet:10.0.16` | `sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7` |
| `postgres:18.7-bookworm` | `sha256:e742a2668255221388004f3a42b6150a2103f5054ab3a4a93ae9e4f01e551c35` |
