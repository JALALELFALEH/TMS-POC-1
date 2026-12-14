# ADR 0003: Isolate tenants in shared tables

**Status:** Implemented for P1; see the [verification report](../reports/P1-report.md) for the acceptance status.

**Context:** The first deployment targets two companies. The longer-term hypothesis is 100 companies and 400,000 invoices per month. P1 validates isolation without implementing business modules or treating those figures as current traffic.

**Decision:** Use one PostgreSQL database and shared tables. Tenant-owned rows use `(tenant_id, id)` primary keys, per-tenant reference uniqueness, and composite foreign keys for tenant-owned relationships. Leading `tenant_id` columns in the primary, uniqueness, and foreign-key support indexes serve tenant-scoped lookups.

| Boundary | Behavior |
|---|---|
| Control plane | `tmspro.tenants` is owned by the migration identity. Runtime has no table privilege. The restricted `tmspro.active_tenant_id()` function, owned by the migration identity, uses a fixed search path and returns only the active tenant corresponding to the transaction setting. Its execution grant is limited to runtime and the owner. It does not return tenant names, codes, or a global list. |
| Application | A scoped, immutable tenant context is required before creating an operation. Each operation gets a fresh, non-pooled EF context. EF filters both tenant-owned entities and validates tracked writes, including assignment of new rows and rejection of conflicting ownership. |
| Database | Both tenant-owned tables enable and force RLS. Visibility and write checks are based on `active_tenant_id()`. Missing, empty, malformed, unknown, and inactive tenant identifiers have no permitted rows. Column-specific update grants deny ownership changes, including raw updates. Composite constraints independently reject cross-tenant links. |
| Credentials | The API uses the existing runtime user. Runtime does not own protected tables, cannot assume migration or bootstrap roles, and has no `BYPASSRLS`, DDL, or `TRUNCATE` privilege. Migration history is accessible to the migration identity, not runtime. |

The operation begins a transaction, sets `app.tenant_id` with a parameterized `set_config(..., true)`, and verifies the active tenant on that connection before calling application code. Commit and rollback end the setting. Exception and cancellation paths dispose the transaction before releasing the connection. Npgsql may pool physical connections; EF contexts and tracked entities are not shared across operations. Do not return a deferred query or allow work to outlive the operation. No automatic retry is configured; if a future operation is safe to retry, rerun the entire operation with the same trusted identity, a fresh context, and a new transaction.

**Trust boundary:** Query filters are a convenience. Bulk commands, raw SQL, and `IgnoreQueryFilters()` can bypass them, so database grants, constraints, and RLS are independently required. The runtime role can set the custom PostgreSQL setting. Arbitrary SQL execution as that role is outside the trust boundary and is unsafe. RLS using a trusted application setting is defense in depth, not authentication or authorization.

**P2 integration point:** Replace the unassigned scoped `TenantContext` registration with a trusted resolver that verifies the authenticated principal's tenant membership and authorization before constructing the immutable scope. A caller-provided tenant selector is not proof of membership. P1 does not resolve tenants from HTTP, expose tenant endpoints, or add a global bypass. P0 health endpoints remain independent of tenants.

**Alternatives:** A schema or database per tenant increases provisioning and migration overhead for the initial rollout. EF filters alone do not cover raw SQL or bulk operations and cannot enforce tenant-aware foreign keys.
