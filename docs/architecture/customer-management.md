# Customers — P4-A

P4-A adds customer master data to the existing ASP.NET Core modular monolith. The `Customers` module defines the entity and field bounds. HTTP contracts are under `/api/v1/clients`; EF mapping and migration live alongside the existing access infrastructure. There are no customer pages, invoice operations, transport links, fiscal identification rules or real customer data in this phase.

## Data and isolation

`tmspro.clients` has a UUID primary key `(TenantId, Id)`, a restrictive FK to `tenants(id)`, and `UNIQUE (TenantId, Reference)`. Invoice FK design can use `(TenantId, CustomerId)` without allowing cross-tenant relationships. Additional indexes start with tenant ID: `(TenantId, CompanyName, Id)` and `(TenantId, IsActive, Reference, Id)`. Substring search is bounded at the API and uses a parameterized predicate; no claim is made that the B-tree indexes accelerate arbitrary substring matches.

| Field | Rule |
|---|---|
| `Reference` | Required, at most 40 characters. Trim, accept only ASCII letters/digits plus `.`, `_`, `-` with a letter/digit first, then store uppercase invariant under PostgreSQL `C` collation. Case and surrounding whitespace do not distinguish references. Different tenants may share the same reference. |
| `CompanyName` | Required, trimmed, at most 160 characters. |
| `Email`, `Phone` | Optional, trimmed, at most 254 and 40 characters respectively. Email uses basic syntax checking, not verification; phone is plain text. |
| `BillingAddress`, `TaxIdentifier` | Optional, at most 500 and 80 characters respectively. Address supports newlines. Tax ID is generic POC text, not a certified local fiscal field. |
| `IsActive` | True on create. Activation and deactivation preserve the same record. Inactive records remain readable by authorized users; future invoice operations must reject inactive customers. No permanent delete. |
| UTC timestamps and version | `timestamptz` creation/update timestamps. Positive `bigint` concurrency token, bounded to JSON’s safe integer range; increments only for persisted changes. |

Optional blank fields become null. JSON fields that are not in the contract are rejected, notably ownership, status on create/update, timestamps and IDs. Maximum lengths and key/reference/version constraints are enforced in PostgreSQL; format/optional-field validation is additionally enforced by the server.

Authenticated tenant writes reuse `AccessRequests.InTenant`: the actor and membership and current permissions are checked, the existing transaction-local tenant setting is used, and writes take the existing tenant lock. The `AccessDb` customer filter fails closed without the verified scope and is cleared after use. Forced RLS applies `USING` and `WITH CHECK` with `tmspro.active_tenant_id()`. There is no platform alternative policy. Runtime cannot update ownership, ID or creation date, delete, truncate, own the schema, or bypass RLS. Connection pooling does not persist tenant state beyond the transaction. As in P1–P3, arbitrary SQL access under the runtime identity is outside the trusted application boundary; the application, not PostgreSQL session settings, authenticates the actor.

## Permissions and audit

Customer read, create, update, activate and deactivate each require their corresponding `clients.*` permission. The built-in tenant administrator roles receive them; assignments to other roles are handled by existing delegation checks. A platform role without tenant membership conveys no customer rights. No customer permission is mapped to a commercial feature: customer reference data is separate from `INVOICING`, and no customer permission confers invoice creation. Future invoice writes must require both the relevant permission and the effective `INVOICING` entitlement.

The four `client.*` mutations append audit entries (actor, tenant, target UUID, action, outcome, correlation and time) in the same transaction as the customer mutation. No customer field values are copied to audit. Authenticated forbidden attempts use the existing denial audit path; tenant-hidden or absent IDs return the same `404` and are not looked up outside tenant scope. Runtime has no audit history update/delete rights.

## REST contracts

| Method and path | Success | Contract |
|---|---:|---|
| `GET /api/v1/clients` | `200` | `clients.read`; returns `{ page, pageSize, hasMore, items }`. `page` defaults to 1 (max 10000), `pageSize` defaults to 25 (max 100). `active=true/false` filters; omitted returns both. `search` is a trimmed, case-insensitive literal substring of reference or company name (max 160, with SQL wildcards escaped). `sort` accepts `reference` (default), `-reference`, `companyName`, `-companyName`; ID ascending breaks ties. Independent page requests do not promise a point-in-time snapshot under concurrent edits. |
| `POST /api/v1/clients` | `201` | `clients.create`; send `reference`, `companyName`, and optional contact/billing fields; response and `Location` provide the new customer. |
| `GET /api/v1/clients/{id}` | `200` | `clients.read`; includes inactive records. |
| `PATCH /api/v1/clients/{id}` | `200` | `clients.update`; send `concurrencyVersion` and at least one editable field. Omitted fields are unchanged; explicit null clears optional fields. Returns updated representation. |
| `POST /api/v1/clients/{id}/activate` | `200` | `clients.activate`; send `concurrencyVersion`. A request matching the current version and already-active state is a no-op. |
| `POST /api/v1/clients/{id}/deactivate` | `200` | `clients.deactivate`; same version/no-op rules. |

Contracts are registered with Development OpenAPI. HTTP `400` covers invalid fields, search/filter/pagination and antiforgery; `401` anonymous; `403` insufficient membership or permission; `404` unknown or inaccessible customer; `409` duplicate reference, stale version or storage concurrency conflict. Request validation and conflict handling use the existing Problem Details pipeline. Mutations require an authenticated cookie and existing CSRF cookie/token. No cache is introduced.

## Migration and regression procedure

1. Confirm the dedicated local `desktop-linux` context, project, isolated network, database container and matching ignored credentials. Create a custom-format backup with `pg_dump -Fc` and record its SHA-256. Restore it into a **new** isolated database using `pg_restore --exit-on-error --single-transaction`. Compare application counts, migration history and forced-RLS counts before rollout. Do not reset or reuse the primary volume as a test fixture.
2. Against a separate fixture DB, use the verified P2/P3 migration/seed order ([P2](p2-operations.md), [P3](p3-operations.md), [P3-R](../reports/P3-R-report.md)). Build the pinned migrator with locked dependencies and run `dotnet /app/TmsPro.Migrator.dll tmspro_poc01_p4a_test` in the private network under the migration identity. The application does not migrate on startup. Apply `20261214165316_CustomerManagement` first to the isolated target and verify the new table, five permissions, grants and forced policies. Backfill of existing built-in administrator roles uses migration-role-only policies created and dropped inside that migration transaction, without disabling forced RLS. No destructive downgrade is supplied.
3. Run the Development API on that isolated database with private alias `p4a-api`, separate Data Protection keys, and the restricted runtime credential only. For the local POC test fixture, use the documented loopback development-cookies and diagnostic flags and set login rate limiting to 200; do not use those overrides in production. Build `backend/tests/TmsPro.Customers.IntegrationTests` with its lock file. Attach a one-off pinned .NET SDK container to the same private network and run `dotnet vstest /app/TmsPro.Customers.IntegrationTests.dll /TestAdapterPath:/app` with only the matching migration/runtime and fictional fixture secrets passed to the runner. Like the existing suites, the runner uses the permitted local Host header with private Docker routing. The suite restricts SQL to `tmspro_poc01_p4a_test`; CL25 temporarily injects a deferred audit trigger only there and removes it in `finally`.
4. Re-run MT/AU/FM with their documented isolated database names, aliases, rate fixture, and real restart fixtures. Use new test databases or an independent Compose project rather than overwriting any existing database or volume. Keep existing running POC stacks untouched. See [the P4-A report](../reports/P4-A-report.md) for actual evidence and [the financial proposal](financial-model-proposal.md) for the separately gated P4-B design.
