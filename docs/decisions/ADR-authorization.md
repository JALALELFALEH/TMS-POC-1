# ADR: Verify tenant memberships and permissions on every request

**Decision:** Separate global identity, platform privileges, membership, and per-tenant RBAC. Resolve the actor before the selected tenant, and enforce permission policies and business rules after the immutable tenant context is set. Keep forced RLS and enforce tenant-owned relationships with composite foreign keys.

**Alternatives:** Long-lived role claims become stale. Treating a platform role as a tenant-wide bypass breaks the isolation boundary. Relying on EF filters alone does not constrain raw SQL or bulk writes.

**Consequences:** A change to account state, membership, roles, or permissions affects subsequent requests without waiting for a cookie to expire. Tenant administration checks delegation authority on the server. Commercial entitlements can be introduced as a distinct requirement in P3.
