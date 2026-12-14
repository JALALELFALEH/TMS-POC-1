# Phase P2 verification report

**Final status: PASS for the local POC.** xUnit reported **32 passed, 0 failed, 0 skipped** for P2 and **20 passed, 0 failed, 0 skipped** for P1 after the rollout. Playwright and certificate-verified HTTPS checks also passed. This is not a production security sign-off.

## Baseline and recovery

- Workspace: `C:\Users\DELL\Desktop\TMS-PRO-POC-01`. Git baseline `22c7b3b69cc3386c6a636f9cd0269b31b8dad94a` preserves the verified P1 source, including its previously uncommitted files. P2 changes remain in the working tree. Git ignores `.env`; neither credentials nor key material are included in the source changes.
- Direct and proxied P0 health checks and all 20 P1 tests passed before implementation. The existing database had its original role separation, private network, and forced RLS.
- The custom archive `.git/p2/before-p2.dump` has SHA-256 `25a9d8f2712a18bc6234850a3b3f0c22e4fd65bde3fa7c2b6a9f9fd97db7b805`. Restoring it into `tmspro_poc01_p2_test` with `pg_restore --exit-on-error --single-transaction` succeeded. The two P1 tenants and both forced RLS policies were present after restore. The original PostgreSQL volume was preserved.

## Implementation and rollout

| Location | Change |
|---|---|
| `backend/src/TmsPro.Infrastructure/Access/` | Identity EF model, memberships, tenant roles and assignments, permissions, sessions, audit log, migration and RLS grants. |
| `backend/src/TmsPro.Api/Access/` and `Program.cs` | Cookie authentication, antiforgery, authoritative request checks, administration, and gated isolation routes. |
| `backend/tools/TmsPro.Migrator/` | Explicit operations for the versioned migration and idempotent seed accounts. |
| `backend/tests/TmsPro.Access.IntegrationTests/` | 32 xUnit cases using HTTP, Identity cookies, and real PostgreSQL. |
| `frontend/src/`, `frontend/tests/`, `frontend/vite.config.ts` | Sign-in, dashboard, tenant selector, administration, denied page, Playwright and HTTPS verification. The P0 status page remains available. |
| `backend/Dockerfile`, `docker-compose.yml`, dependency lock files, `README.md`, `docs/` | Restricted key volume, reproducible dependencies, and operating and architecture documentation. |

The migration `20261214135043_IdentityAndAccess` ran as `tmspro_poc_migration` in the restored test database and then the primary POC database. A second explicit run left one identity migration, five fictional accounts, four tenant memberships, and one global platform administrator on the primary database without changing the existing passwords. Isolation test rows remained confined to the test databases. The runtime API received neither migration credentials nor seed passwords.

ASP.NET Core Identity with EF Core uses a global **user** record; administrative **memberships** and **roles** are distinct from global platform privileges. The server checks the stored session, account, active membership and enterprise before establishing the immutable request context. Permission policy checks use current tenant assignments. Role and permission replacements are bounded by the caller's effective delegation authority and tenant changes serialize for the last-administrator guard. Role and membership relationships also carry tenant-aware database constraints.

The HttpOnly cookie uses `SameSite=Lax` and a non-sliding eight-hour session. Antiforgery uses a separate HttpOnly `SameSite=Strict` cookie and request token. Both cookies were verified as `Secure` over local certificate-verified HTTPS; the normal loopback Development setup explicitly permits HTTP. Logout permanently revokes the session. Account deactivation revokes existing sessions; membership deactivation blocks only that tenant. The Data Protection directory owner and mode were verified as UID `1654` and `0700`.

Forced RLS covers P1's two isolation tables and P2's four membership/authorization tables. Tests confirmed restricted runtime attributes, cross-tenant constraint enforcement, policy alteration denial, and append-only audit behavior. The browser has no session identifiers in localStorage or sessionStorage.

## API and pages

The OpenAPI document at `http://127.0.0.1:5180/openapi/v1.json` exposes the P0 routes plus these groups:

| Group | Contracts under `/api/v1` |
|---|---|
| Authentication | `GET /auth/csrf`, `POST /auth/login`, `POST /auth/logout`, `GET /auth/me` |
| Tenant context | `GET /auth/tenants`, `POST /auth/select-tenant`, `GET /tenant/profile` |
| Users | `GET /users`, `POST /users`, `PATCH /users/{id}`, `POST /users/{id}/disable` |
| RBAC | `GET /permissions`, `GET /roles`, `POST /roles`, `PUT /roles/{id}/permissions`, `PUT /users/{id}/roles` |
| Local diagnostics | `GET /isolation-records`, `GET /isolation-records/{id}`, `POST /isolation-records`; enabled only with the explicit Development flag |

Verified API behavior includes `401` for unauthenticated requests, `403` for authorization denials, `404` for unknown or inaccessible scope and disabled diagnostics, `400` for malformed requests and failed CSRF checks, `409` for protected conflicting changes, and `429` for rate limits. The API does not redirect challenges to HTML.

Vite serves the P0 connectivity page, sign-in, authenticated dashboard, tenant administration, and denied view at `http://127.0.0.1:5173`. Frontend authorization information comes from the API. The API and the private PostgreSQL instance were left running.

## Integration test results

| ID | Result | Verified behavior |
|---|---|---|
| AU01 | PASS | Valid credentials created a session, HttpOnly cookie, and active scope. |
| AU02 | PASS | Invalid password returned generic `401`. |
| AU03 | PASS | Unknown email returned the same generic `401`. |
| AU04 | PASS | Anonymous reads and mutations on protected routes returned `401`. |
| AU05 | PASS | User without the record permission received `403`. |
| AU06 | PASS | User with the record permission could read. |
| AU07 | PASS | Disabled user could not sign in or use the old cookie; re-enabling the account did not resurrect the revoked session. |
| AU08 | PASS | Disabling the selected tenant denied the existing session's tenant request. |
| AU09 | PASS | Disabled membership was omitted from the tenant list and denied tenant access. |
| AU10 | PASS | User without B membership could not select B. |
| AU11 | PASS | A could not access B's isolation record. |
| AU12 | PASS | A admin could not modify B's membership; the stored value remained unchanged. |
| AU13 | PASS | A admin could not assign a B role. |
| AU14 | PASS | Reserved global role name and injected platform privilege were rejected. |
| AU15 | PASS | Ordinary user could not assign their own privileged role. |
| AU16 | PASS | Removing permission denied the next request in the existing session. |
| AU17 | PASS | Revoking membership denied the next request in the existing session. |
| AU18 | PASS | Logout revoked the session and replay returned `401`. |
| AU19 | PASS | An expired database session was denied. |
| AU20 | PASS | Missing and invalid antiforgery tokens were rejected, including login and logout coverage. |
| AU21 | PASS | Five failures locked the account; the separate rate-limited API returned `429`. |
| AU22 | PASS | Manipulated client tenant and role data did not confer access. |
| AU23 | PASS | Forty concurrent A/B HTTP reads returned only their respective tenant's rows. |
| AU24 | PASS | Global platform administrator without membership could not read tenant records. |
| AU25 | PASS | Custom role creation, grant replacement, assignment, management reads, and authorized access worked. |
| AU26 | PASS | Grant beyond the caller's delegation authority was denied. |
| AU27 | PASS | Removing the last active tenant administrator returned `409`; membership remained active. |
| AU28 | PASS | A valid cookie remained valid after an actual API restart with the same key volume. |
| AU29 | PASS | Successful security events had actor, tenant, target and correlation data; the tested password and cookie did not appear in audit rows. |
| AU30 | PASS | A legitimately multi-tenant user could switch both ways and never read B's fixture under A. |
| AU31 | PASS | Forced RLS, runtime role restrictions, a direct cross-tenant role assignment failure, and audit tamper denial were verified. |
| AU32 | PASS | P0 endpoint checks passed in the P2 suite; the separate P1 xUnit regression suite passed 20 of 20. |

## Additional verification and limitations

- Playwright `1.65.0` exercised browser login, enterprise selection, a permission denial, empty session storage, logout, and old-cookie replay plus manipulated client state. The temporary B membership was removed from the isolated database after the run.
- An isolated local `Production` configuration was tested using HTTPS with certificate validation enabled. Both cookie attributes were verified, and the isolation route returned `404` despite an enabled configuration flag. No operating-system trust policy was changed.
- P0 direct and proxied liveness and system status stayed `200` during a real PostgreSQL stop, readiness returned sanitized `503`, and direct and proxied readiness recovered after PostgreSQL returned. Frontend lint passed with zero diagnostics and the production build succeeded.
- The first P2 HTTP run exposed a `500` for an unmapped JSON field. Route binding was configured to return `400`; the complete suite subsequently passed. The final image ID is `sha256:d910b6132313252ff200e5429002504cd2c2a0b009c9cb5cb87dbb3b97849437`. The P1 image remains locally tagged as `tms-pro-poc-01-api:p1-baseline`.
- The existing platform stack was not upgraded. New dependencies are Identity EF Core `10.0.16`, matching EF design tooling for migrations, and Playwright `1.65.0` as a development dependency. The new xUnit project uses the existing test package versions.
- The Key ring is local and unencrypted at rest by a separate key manager. Rate limiting is process-local. Arbitrary SQL access through the runtime identity remains outside the trust boundary. Production key management, HTTPS ingress, MFA, account recovery, distributed throttling, and broader hardening require later assessment.

**Remaining P2 blockers:** None. No P3 work was started. See the [operations guide](../architecture/p2-operations.md), [authentication design](../architecture/authentication.md), and [authorization design](../architecture/authorization.md).
