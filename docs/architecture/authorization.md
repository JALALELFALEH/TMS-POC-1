# Authorization and tenant membership

| Data | Access boundary |
|---|---|
| Identity users | ASP.NET Core Identity uses global lookup and account state before tenant resolution. Tenant administration does not expose the global user table. |
| Platform administrators | Separate `platform_administrators` table. Runtime can read it, but only the explicit seed/operator path can write it. A platform role grants no tenant access. |
| Sessions | Global server-side tickets. The API limits each query to the authenticated user and session and checks that the session is active before accepting it. |
| Tenant memberships | The transaction-local actor setting permits self-lookup of active memberships before a tenant is established. The restricted tenant-name function returns a name only if the actor has an active membership in that active enterprise. Tenant-scoped admin operations use the verified tenant setting. |
| Roles and assignments | Forced RLS on membership, role, role-permission, and user-role tables. Composite keys prevent linking a role or membership from another tenant. The global permission catalogue is read-only at runtime. |
| Tenant-owned records | Existing P1 EF filters and forced RLS remain in effect. The API uses an immutable tenant context, bound transaction-locally by `TenantOperation`. |
| Audit events | Runtime can append events, but cannot read, update, or delete the audit table. Success audit entries for administration mutations commit with the data change. |

## Request checks

Authenticate the cookie, validate the active global account and session, verify the selected enterprise through the actor's active membership, construct the immutable tenant context, and evaluate an explicit permission policy. Apply business rules only after these checks. Phase P3 can add an entitlement policy requirement for commercially controlled routes; P2 contains no entitlement provider or permissive default.

The API requires an authorized tenant selection. A user with exactly one active membership is automatically scoped after login; a user with multiple memberships selects one. The selection belongs to the server-side session, so switching in one tab affects subsequent requests in other tabs sharing that session. In-flight operations retain the tenant snapshot they started with. The client cannot grant membership through a request body, frontend state, or headers.

## Delegation and membership management

- A tenant administrator is represented by the protected built-in `TenantAdministrator` role. Custom names are unique per tenant. Reserved names cannot be used to create custom roles, and tenant administration cannot assign a platform privilege.
- Role permission edits and role assignments require explicit permissions. The caller must hold every existing and proposed permission affected by a replacement. A caller cannot edit a role assigned to them or assign roles to themselves.
- Mutating membership and role endpoints serialize changes within an enterprise using a transaction-scoped advisory lock. The server rechecks membership and permissions inside that transaction. An operation cannot disable the final active tenant administrator or remove their administrator role.
- Tenant administrators edit the membership display name and active membership status, rather than global account credentials or status. Creating a user for one enterprise does not attach a membership to an existing global identity. The administrator cannot use it to take over an existing account. A global account deactivation is an operator action outside the tenant API; the operator must review administrator coverage in affected enterprises first.

The database roles use transaction-local settings established by trusted server code. Arbitrary SQL execution as the application role is outside this trust boundary and is unsafe. Identity and session storage are global application tables with purpose-specific grants; they do not confer a global bypass on tenant-owned tables.
