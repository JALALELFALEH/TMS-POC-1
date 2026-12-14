# Feature management

P3 adds a `FeatureManagement` module to the modular monolith. It defines the feature catalogue, dependency graph, tenant grants, and effective-state resolver. ASP.NET Core uses the existing authenticated actor, tenant membership, and RBAC checks. The module has no separate deployable or cache.

## Catalogue and configuration

`features` contains stable unique codes, labels, descriptions, availability, implementation and configuration metadata, and UTC timestamps. `feature_dependencies` and `feature_permissions` link existing definitions and permissions with relational keys. `tenant_features` has a composite `(TenantId, FeatureId)` primary key and stores the configured grant, typed configuration, grant actor, last editor, timestamps, and a version.

| Code | Type | Dependencies |
|---|---|---|
| `INVOICING` | Future commercial definition | None |
| `PAYMENTS` | Future commercial definition | `INVOICING` |
| `PARTIAL_PAYMENTS` | Future commercial definition | `PAYMENTS` |
| `POC_CONFIGURABLE_ACTION` | Local technical action | None |

The catalogue can mark existing definitions active or inactive. New feature implementations, mappings, and catalogue dependencies require a reviewed migration and application change. The database rejects missing dependency references, self-dependencies, and cycles. The resolver also fails closed on unknown or cyclic dependencies.

POC configuration schema version `1` uses a required integer `limit` from `1` through `10000`. The first grant uses `10` until explicitly configured. Unknown request fields, unsupported versions, and invalid limits are rejected. Both value and version are stored in typed columns, not JSONB. The commercial audit stores before/after payloads as JSONB; it does not govern authorization.

## Decision rules

1. Validate the session and account, selected enterprise, and active membership.
2. Check the user's existing RBAC assignment.
3. Match the endpoint's declared commercial permission to its required feature. Missing mappings fail closed. If a permission maps to more than one feature, **all** mapped features must be implemented and effective.
4. Resolve configured grants, active definitions, configuration and every dependency. A missing grant denies access. Future definitions can be recorded as commercially effective, but are not implemented permissions or executable operations.
5. Apply the operation-specific rule. The POC endpoint accepts a quantity of `1` through the tenant's configured limit, including the boundary, and records an allowed action as a technical isolation record.

The in-process authorization handler protects direct HTTP callers and the React UI equally. It loads a committed database view on every request. Tenant RBAC edits cannot add an unavailable permission or assign a new role containing one. Existing stored assignments are kept and become usable again only if the feature and dependencies are effective and the rest of the authorization decision passes.

## Revocation and reactivation

Every protected request starting after a committed revoke observes the new state. A request that already passed its checks can finish; P3 does not cancel in-flight work. Parent revocation or definition deactivation leaves child grants, configuration, audit history, and existing records intact. Restoring the parent can make a child effective again without regranting it.

Company grant changes serialize with tenant RBAC mutations through a transaction-level advisory lock. The caller must supply the current row version (`0` for a missing grant); a stale version returns `409`. EF also checks the version in its update. React reloads the server state before allowing the operator to retry.

P4 and P5 should add stable permissions and explicit endpoint mappings when implementing their business capabilities. Define historical read/export behavior there. No invoice, payment, or historical financial policy is implemented in P3.
