# P7 security audit — CONDITIONAL PASS

No unresolved critical or high-severity finding was identified within the local POC scope. Started from clean `main` at published P6 `4bc0f181aaa373bd8f634b43155e555272e7aa1d`, verified against `origin/main`. Fresh checks used the separate `tms-pro-poc-01-p7-4bc0f18` fixture and private PostgreSQL 18.7. Existing environments, databases and volumes were preserved.

| Severity | Finding and disposition |
|---|---|
| Medium — fixed | Payment recovery persisted amount, method, date, reference and notes in `localStorage`. It now retains only the scoped operation marker there; the payload lives in the initiating tab's `sessionStorage`. Startup scrubs legacy payloads without dropping the marker. Replay still requires explicit confirmation, the original key and existing access checks. The UI does not display the draft payload when posting or read access is unavailable. |
| Low — open | Tab storage is still readable by same-origin scripts and can survive reload. If the initiating tab's payload is unavailable or a legacy payload was scrubbed, an authorized operator must reconcile the payment before clearing the marker; the app will not generate a replacement key. |
| Low — open | Fictional P6 logins were previously disclosed in the local conversation, not in the repo. Treat them as disclosed; do not reuse them. Accepted fixtures were not rotated or reseeded. |

## Evidence

- **Inherited 365 accepted cases, not rerun:** cross-tenant and IDOR denial, forced RLS with pooled connections, RBAC and entitlement revocation, payment/history/balance separation, session revocation and CSRF, financial immutability and atomic idempotency. See P6 GI10–17, P5-A PY12, PY18–55/PY57 and P2 AU14–24.
- **Fresh recovery:** strengthened PU17/PU18 passed against real PostgreSQL: lost response after commit, same-key replay without duplicate, reload in the initiating tab, no payload/replay in a separate tab, legacy scrub and post-recovery cleanup. Strict lint and production build passed. Local evidence: `tms-p7-4bc0f18/recovery-b3498b27/results.json` under `%LOCALAPPDATA%\Temp\opencode`.
- **Fresh database verification:** 14 forced-RLS tables; runtime cannot create in the application schema or assume the migration role; neither role has superuser, bypass-RLS, role-creation or database-creation privileges. Runtime grants: payments `SELECT`, receipts `INSERT,SELECT`. Two payments, two receipts, two successful audit entries and zero overpaid or nonvalidated paid invoices.
- **Fresh Production-mode HTTPS check:** auth and CSRF cookies were `Secure` and `HttpOnly` with `SameSite=Lax` and `Strict`, respectively. OpenAPI and both development-only routes returned `404` even with their development flags set. Anonymous session lookup returned `401`; health bodies disclosed only status.
- **Source and dependencies:** reviewed React rendering and SQL input paths (React text rendering, EF parameters/interpolated SQL, constant raw statements); no confirmed XSS or SQL injection found in reviewed paths. Published tracked tree scan found no matching credential or private-key artifacts. npm lockfile and NuGet API dependency graph checks reported no advisories from configured sources; container OS layers were not scanned.

Production admission remains conditional on ingress/TLS and health-route policy, production key protection, and keeping the database/runtime credential outside untrusted access. PostgreSQL tenant context trusts the authenticated application; RLS does not make a stolen runtime credential safe. No commit, push or P8 work.
