# ADR 0001: Deploy one backend with module boundaries

**Status:** Accepted for P0.

**Context:** Two developers are building a foundation for an initial two-company launch. The 100-company and 400,000-invoices-per-month figures are future hypotheses.

**Decision:** Use one ASP.NET Core API, one React frontend, and one PostgreSQL instance. Keep domain modules, the API, and infrastructure in separate project directories. Use REST and OpenAPI for the external API contract. Use Vite's same-origin proxy for local browser requests.

**Alternatives:** A single unstructured application provides fewer starting boundaries. Independently deployed domain services introduce network and operations work before those boundaries have been validated.

**Consequences:** One backend is straightforward to build and deploy, and tests can cover database connectivity through the real API. Domain modules and capacity validation are deferred to approved phases.
