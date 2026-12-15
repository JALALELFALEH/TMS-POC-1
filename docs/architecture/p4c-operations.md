# Run P4-C locally

Use the P4-C Vite profile to exercise real customer and invoice operations against a separate Development API and private PostgreSQL. The verification workspace uses these loopback endpoints:

| Environment | Frontend | API |
|---|---|---|
| Original POC | `http://127.0.0.1:5173` | `http://127.0.0.1:5180` |
| Accepted P4-B | — | `http://127.0.0.1:5480` |
| P4-C browser fixture | `http://127.0.0.1:5490` | `http://127.0.0.1:5481` |

Restore the verified P4-B backup to a separate project following [P4-B operations](p4b-operations.md), and apply the customer and invoice migrations using the explicit migrator. For this run, `tms-pro-poc-01-p4c` has its own network, PostgreSQL volume and Data Protection keys and uses the accepted P4-B API image with `PocDatabase__Name=tmspro_poc01_p4b_test` in that separate PostgreSQL instance. Expose only the API on loopback `5481`; do not publish a database port.

To restart the existing fixture after Docker Desktop starts:

```powershell
docker --context desktop-linux start tms-pro-poc-01-p4c-postgres-1
docker --context desktop-linux start tms-pro-poc-01-p4c-api
```

From `frontend`, start the isolated frontend:

```powershell
npm.cmd ci
npm.cmd run dev -- --mode p4c
```

If the original Vite instance is already serving the same checkout, keep its dependencies in place and use its installed packages to start the P4-C instance with `npm.cmd run dev -- --mode p4c --bypass-lock`. Run the separate locked installation in an ignored staging copy to avoid changing running dependencies.

The mode forwards `/api` and `/health` to one API. The proxy exposes `tms-p4c-auth` and `tms-p4c-csrf` to the browser, translates only that cookie namespace back to upstream names, and preserves cookie attributes. Other cookies are not sent upstream. Browsers do not isolate cookies by port; separate names and independent Data Protection credentials are both intentional. There is no CORS exception. The production asset build still uses relative URLs and requires a same-origin deployment outside Vite.

## Run acceptance tests

With both frontends and both local APIs running, set `POC_CHROME_PATH`, `POC_P4C_ARTIFACTS`, and the local fictional seed password variables in process memory. From `frontend`, run:

```powershell
node.exe tests/p4c.e2e.mjs
```

Use a disposable P4-C fixture, never the original production-like development database. The script uses separate browser contexts and temporarily stops only `tms-pro-poc-01-p4c-api` for UI27. It records outcomes and real screenshots in the artifact directory and verifies invoice, receipt and audit counts from the private test database. UI20 observes a real upstream commit before dropping the response with Playwright.

Run the [backend suites](p4b-operations.md#build-and-run-tests) serially in their dedicated fixture projects. Keep test case concurrency intact. Verify the original and P4-C `health/live`, `health/ready` and `api/v1/system/status` responses after recovery. For a database outage, stop only the P4-C test PostgreSQL container, verify `200/503/200`, then restart that same container. No data reset is required.
