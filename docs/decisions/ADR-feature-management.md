# ADR: Committed tenant entitlements checked alongside RBAC

**Decision:** Keep the catalogue global, tenant entitlements in a dedicated RLS table, and user permissions in the P2 role model. Load committed commercial configuration at authorization time. Use explicit dependencies and an AND rule for required features.

**Alternatives:** Cookie entitlements would become stale after a commercial change. Treating feature grants as permission assignments would merge sales configuration with tenant authority. A distributed service or cache would introduce invalidation and deployment complexity not needed for the initial two-company rollout.

**Consequences:** Revocation applies to subsequent requests without logout or deployment. A single PostgreSQL transaction can commit configuration and its audit entry together. Future capabilities can reuse the catalogue without gaining executable operations before their implementations exist. The 100-company and 400,000-invoice-per-month figures remain future hypotheses.
