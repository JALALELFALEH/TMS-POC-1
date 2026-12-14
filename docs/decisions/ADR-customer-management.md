# ADR: Tenant-owned customer master data independent of invoicing

**Decision:** Add a minimal `Customers` domain module and `/api/v1/clients` routes in the modular monolith. Store only customer master data in shared tenant tables with a composite key, case-normalized tenant-scoped references, immutable ownership, forced RLS, and a version checked by EF and by the REST contract. Retain inactive rows for authorized historical reads. No delete, customer numbering service, or CRM workflow.

**Authorization:** Keep existing request, RBAC, CSRF, role delegation and transaction handling. Customer references are shared business data and their five `clients.*` permissions do not depend on or imply invoicing. Reuse the existing audit store in the same transaction as each mutation. The platform role never bypasses tenant membership or customer RLS.

**Alternatives:** Gating customers on invoicing would couple independent reference data to a commercial capability. A new authorization engine, service or database would duplicate the existing trust boundary. Hard deletion would break the future invoice relationship and historical access.

**Consequences:** Tenant admins can manage customers without an invoice subscription; custom role grants remain bounded by delegation authority. Future invoice mutations must separately require effective commercial entitlement and their own permissions. Future invoices can use a tenant-aware customer FK and a historical billing snapshot rather than live customer metadata. The fiscal, numerical and historical read policies in the financial proposal remain subject to P4-B approval.
