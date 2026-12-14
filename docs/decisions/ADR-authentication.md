# ADR: Identity cookies with revocable database sessions

**Decision:** Use ASP.NET Core Identity with EF Core for the account and password lifecycle. Use first-party cookie authentication with antiforgery validation and a PostgreSQL session record validated on every authenticated request.

**Alternatives:** A self-contained long-lived cookie would make revocation harder. A token stored by frontend JavaScript would introduce a different storage and refresh threat model. An external provider is outside P2.

**Consequences:** The API needs database access to authenticate requests. Persisted Data Protection keys allow valid sessions to survive restart but cannot restore a revoked session. Loopback HTTP is opt-in in Development; production needs HTTPS and protected key management.
