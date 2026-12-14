# ADR 0002: Isolate the POC database and split PostgreSQL privileges

**Status:** Accepted for P0.

**Context:** The POC needs persistent storage and actual connectivity without using an existing database or production credentials.

**Decision:** Use the dedicated `tms-pro-poc-01` Compose project and its named PostgreSQL volume. PostgreSQL belongs only to the internal database network. The API joins that network and is published only on host loopback. Use three login roles:

| Identity | Purpose and privileges |
|---|---|
| `tmspro_poc_bootstrap` | Container initialization and database ownership. Superuser confined to the dedicated database container. |
| `tmspro_poc_migration` | Owns the `tmspro` schema and can apply future schema migrations there. |
| `tmspro_poc_runtime` | Can connect to `tmspro_poc01` and use `tmspro`. Cannot create objects there. Future migrations must grant the required table privileges explicitly. |

Pass only the runtime password to the API. Keep the three local passwords in an ignored `.env`; access to the local Docker engine is trusted because engine administrators can inspect container environments.

**Alternatives:** A host-published database port is unnecessary for this setup. Using the bootstrap account from the API would grant unnecessary privileges. Reusing a separate project's database or volume would violate the isolation requirement.

**Consequences:** Bootstrap scripts run only on an empty volume. Recreating a container preserves data and role passwords. Rotating passwords requires an explicit database role change and corresponding local configuration update.
