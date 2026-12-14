# Authentication

ASP.NET Core Identity manages the global `ApplicationUser`, its password hash, email normalization, security stamp, and lockout counters using EF Core and PostgreSQL. The application exposes no public registration. Fixture accounts are seeded explicitly through the migration tool.

## Cookies and antiforgery

The React app sends credentials through Vite's same-origin proxy. The API issues an HttpOnly `tms-poc-auth` cookie with `SameSite=Lax`, path `/`, and no `Domain` attribute. It is an eight-hour, non-sliding session. The browser cookie is nonpersistent; browser session-restore behavior is browser-specific and the absolute server expiry still applies.

The default policy sets `Secure` on both cookies. The explicitly enabled `Development` loopback HTTP setting uses `SameAsRequest`, so cookies are not marked `Secure` over that local HTTP connection. Only enable this setting for a loopback POC. Use HTTPS for any deployment beyond it. This phase does not change TLS trust settings.

`GET /api/v1/auth/csrf` issues an HttpOnly `SameSite=Strict` antiforgery cookie and returns the request token with `Cache-Control: no-store`. The frontend sends it in `X-CSRF-TOKEN` on mutations, including login and logout. It fetches a fresh token before each mutation because authentication changes invalidate the identity-bound token. Anonymous protected requests return `401` before mutation validation; an invalid token on an otherwise eligible mutation returns `400`.

## Session lifecycle

1. Identity verifies the password and lockout state. Invalid credentials and disabled accounts receive the same response. The endpoint limits login attempts by the connection's source address, in addition to Identity's five-failure account lockout. The limiter is process-local and resets on restart; the Identity lockout persists in PostgreSQL.
2. Login inserts a server-side session and its audit event in one transaction. The protected cookie identifies the user and session and includes the Identity security stamp. Neither permissions nor tenant membership are trusted as cookie claims.
3. Each protected request verifies the persisted session, expiry, revocation, credential stamp, and active user. It then verifies the currently selected tenant and reloads permissions.
4. Logout revokes the database session before removing the cookie. An account deactivation trigger permanently revokes that account's existing sessions, so re-enabling the account does not resurrect them. Disabling a membership blocks that tenant without signing the user out of other enterprises.
5. The `api-keys` Compose volume keeps Data Protection keys across API restarts. The volume directory belongs to the non-root API user and has mode `0700` in the image. Retained keys decrypt existing unexpired tickets through ordinary key rotation; losing or intentionally replacing the key ring invalidates old cookies. Server-side revocation still applies.

The app stores no session identifiers or tokens in browser localStorage or sessionStorage. It does not use JWTs. The local Data Protection keys are not encrypted at rest by a separate key-management service. Before production, assess protected key storage and rotation, trusted HTTPS ingress and proxy handling, distributed rate limits, session retention, MFA, and account recovery.
