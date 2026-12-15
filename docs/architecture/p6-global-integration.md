# P6 — Global application integration

P6 joins the existing platform, access, customer, invoice and payment views in one application shell. It adds no domain module, financial rule, endpoint, database migration or dependency. The same authenticated API implements P0–P5. The database and financial transaction boundaries described in the earlier decisions still apply.

## Application shell and boundaries

- Mode `p6` enables the integrated local shell. Production builds use the same shell and still expect a same-origin `/api` and `/health`; the development proxy is not a production ingress. The previous P4-C and P5-B modes remain available for their fixture evidence.
- The main navigation groups access by role, tenant and current permissions. Historical invoice and payment navigation requires read permission, not an active commercial grant. Mutations still use the earlier module-level entitlement checks and backend authorization. An unscoped platform administrator sees the platform tools, not tenant business navigation.
- The global shell rechecks session and permissions on protected route navigation, window focus and explicit request, using a five-second deadline for its read-only session check. Business views separately revalidate effective features. The tenant selector takes the existing browser tenant-switch lock, suspends tenant views while switching, and keys business and admin views by verified scope. Tenant administration uses the same scoped write helper as business views. These browser measures are not authorization: the server revalidates the session, tenant, permission and entitlement in its transaction.
- An unavailable session service hides protected content and offers an explicit connection retry. Definitive expiry presents sign-in and never replays an operation. Retry verifies the session and reloads reads, not writes. The existing invoice and payment recovery flows for an uncertain write outcome remain explicit and actor/tenant-scoped.
- The shell reuses the business design tokens. It adds a keyboard skip link, route focus, current-page links, visible focus indicators and wrapped narrow layouts. Existing platform, tenant-admin and status controls retain some English labels; full translation and accessibility certification are not part of P6.

## One local application

The isolated P6 frontend forwards both `/api` and `/health` to one API on `127.0.0.1:5780`. That API connects to one private PostgreSQL application database in the dedicated project. Vite rewrites only the `tms-p6-*` namespace when forwarding auth/CSRF cookies; other local projects' cookies are not forwarded. A loopback port by itself is not a cookie boundary.

The new [operations guide](p6-operations.md) describes the project guard and the global browser suite. The [report](../reports/P6-report.md) separates inherited P5 evidence from fresh execution. P7/P8 still require independent production security, accessibility, privacy/retention, fiscal/accounting and operations review. Do not put sensitive information in pending browser payment payloads.
