# Commercial control plane

The [Platform overview](http://127.0.0.1:5173/#/platform) is available to `PlatformSuperAdmin`. Its company counts, catalogue counts, search results, entitlements and history come from the API. The platform role never selects a tenant automatically or bypasses existing business-data policies.

Create a company by supplying a code, name and the email of an existing active non-platform identity. The API makes that identity the initial tenant administrator through the existing membership and tenant role model. It neither creates credentials nor changes existing passwords. Deactivating a company stops subsequently authorized tenant requests and preserves its rows and configuration.

## Database boundary

| Database identity / operation | Commercial privileges |
|---|---|
| `tmspro_poc_runtime`, tenant operation | Reads the global catalogue, dependency definitions and permission mappings. Forced RLS limits entitlement reads to the active transaction tenant. It cannot change tenant grants. |
| `tmspro_poc_runtime`, platform operation | A transaction-local platform marker and the actor's current active platform membership authorize the separate entitlement policy. It can insert grants and update the allowed entitlement columns; it cannot delete, truncate or alter them. |
| Restricted platform routines | Fixed search path. Only an active platform actor with the transaction-local marker can list and change company metadata, provision the initial membership, change catalogue availability, or read commercial audit history. They grant no direct runtime access to `tenants` or to the audit table. |
| `tmspro_poc_migration` | Owns new structures and applies reviewed schema changes. No migration or bootstrap credential is present in the running API. |

The database marker is set only after server-side platform authorization, and expires with the transaction. As with P1, arbitrary SQL execution as the application role is outside the trusted application boundary. There is no platform policy on the tenant-owned business tables.

Commercial writes and their success audit entries commit together. Entries contain the actor, tenant where applicable, feature code, previous/new state, timestamp, outcome, and correlation ID. Denials on platform and commercially controlled routes are recorded separately. The platform history routine excludes unrelated audit entries, and the runtime API has no ordinary audit update or delete privilege.

The UI separates stored grants from effective availability, explains blocked dependencies, and asks for confirmation before changes. Tenant users see a technical action only when the backend reports that it is both applicable and executable. A hidden action is not an authorization boundary; the server rejects a stale or direct request too.
