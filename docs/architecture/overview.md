# P0 architecture

TMS-PRO POC-01 is a local foundation for a modular ERP/TMS. Phase P0 checks the service boundaries and database isolation before domain features are introduced.

```text
Browser
  → Vite at 127.0.0.1:5173 (same-origin proxy for /api and /health)
    → ASP.NET Core at 127.0.0.1:5180 (container port 8080)
      → PostgreSQL at postgres:5432 on the private Compose network
```

`TmsPro.Api` owns the REST contracts and application composition. `TmsPro.Infrastructure` registers the EF Core context and the Npgsql data source. The readiness check uses that same data source and the restricted runtime identity for a bounded `SELECT 1`. `TmsPro.Modules` reserves a place for future feature modules. The API is the only backend deployable.

The frontend accepts only the expected HTTP status and JSON payload for each check. If the system endpoint fails, the page shows the backend as unavailable and PostgreSQL as unknown. If system status succeeds but readiness returns a valid `503`, the page shows PostgreSQL as unavailable.

| Endpoint | Response |
|---|---|
| `GET /health/live` | `200` with `{"status":"healthy"}` if the API can serve requests. |
| `GET /health/ready` | `200` with `{"status":"healthy"}` for a successful database probe; `503` with `{"status":"unhealthy"}` otherwise. |
| `GET /api/v1/system/status` | `200` with `{"service":"TMS-PRO POC-01","status":"ok"}` independent of PostgreSQL. |
| `GET /openapi/v1.json` | OpenAPI document in `Development`. |

The database network has no host publication. PostgreSQL uses SCRAM password authentication on that network. The POC uses HTTP over host loopback and does not use TLS inside the private database network.
