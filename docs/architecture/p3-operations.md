# Run and verify P3 locally

Use the authorized workspace and its local `desktop-linux` Compose project. The primary database remains `tmspro_poc01`. Use a separate `tmspro_poc01_p3_test` database for commercial tests.

## Back up and migrate

1. Record a Git baseline, verify Git ignores local secrets, and run P0, P1, and P2 regressions. Use the [P1 backup and restore procedure](p1-operations.md#back-up-the-database) to save a new custom-format archive under `.git/p3`. Restore the archive into the new isolated P3 test database and compare tenant/user counts, migration history, and forced RLS before running migrations.
2. Publish the existing migrator with the pinned .NET SDK. Restore from approved packages and the solution lock files:

   ```powershell
   dotnet.exe restore backend/TmsPro.slnx --locked-mode
   dotnet.exe publish backend/tools/TmsPro.Migrator -c Release --no-restore `
     -o .git/p3/migrator
   ```

3. Run the migration with the isolated test database first, using the explicit migration identity as in [P2 operations](p2-operations.md#back-up-migrate-and-seed). Use `tmspro_poc01_p3_test` in place of `tmspro_poc01_p2_test`. Expect `20261214142508_FeatureManagement` in the identity migration history. The migration inserts the four definitions, the dependency chain, and the POC permission. On active fictional A/B fixtures, it adds the permission to the built-in administrators and Accountant A; it does not grant the commercial feature to either tenant.
4. After verification, apply the same migration to `tmspro_poc01`. Update only the API container using the verified image. Keep the database and Data Protection volumes. Commercial changes after this rollout do not require any container updates or restarts.

Database migrations are not run on API startup. No destructive downgrade is provided; verify recovery by restoring the archive into a separate database.

## Verify P3

- Build `backend/tests/TmsPro.FeatureManagement.IntegrationTests` and run `dotnet vstest` inside the pinned .NET SDK container. Give the isolated Development API the private alias `p3-api`, configure `PocDatabase__Name=tmspro_poc01_p3_test`, and publish it on loopback `5182` for browser checks. Enable the P3 action with `PocFeatures__EnablePocAction=true`. Keep the key volume separate from the primary API.
- Provide fixture secrets and both database credentials only to the test runner. The API receives the restricted runtime credential. FM30 requires a platform cookie and a B `INVOICING` entitlement version recorded in process memory before restarting the isolated API; pass them as `POC_FM_RESTART_COOKIE` and `POC_FM_RESTART_VERSION`. FM31 uses a second local container with alias `p3-production`, `ASPNETCORE_ENVIRONMENT=Production`, and the action flag set. The action route must still return `404`.
- Run Vite as described in [P2 operations](p2-operations.md#verify-the-isolated-deployment), with `TMS_POC_TEST_PROXY=1` on port `5174`. Use the local Chrome executable, pass the platform, Accountant A and Administrator B fixture passwords from the local seed file, and run `node tests/commercial.e2e.mjs` from `frontend`.
- Use `POC_ACCESS_TEST_DATABASE=tmspro_poc01_p3_test` for the P2 HTTP regression suite with the isolated API also aliased as `p2-api`. Its separate rate-limit fixture remains `p2-rate`. Run the P1 suite against its own test database and the updated primary API. Run frontend lint and build, and recheck P0 readiness and recovery.

To open the feature controls, sign in with the existing fictional platform account and use [Platform overview](http://127.0.0.1:5173/#/platform). [System status](http://127.0.0.1:5173/#/status) and the P2 pages remain available. Test outcomes and backup details are in the [P3 report](../reports/P3-report.md).
