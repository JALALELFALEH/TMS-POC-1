# P4-B invoice numbering

An invoice receives a final number when its validation transaction commits. Drafts have no invoice number. The POC format is `FAC-2026-000001`: the four-digit year comes from the stored invoice date, and the six-digit suffix comes from a counter for that tenant and year.

The POC accepts dates from `2000-01-01` through `2099-12-31`, inclusive. Dates have no time or time zone; the date of validation and the server's clock do not determine the numbering year. A counter holds the last issued value from `1` through `999999`. Exhaustion returns a conflict and leaves the invoice a draft. A new year starts its own counter. Two tenants can have the same formatted number.

## Allocation transaction

1. Acquire the existing tenant write lock and establish transaction-local tenant scope.
2. Verify actor permissions, entitlement, the replay key, draft status, version, active customer, and amounts.
3. Insert or atomically increment the row keyed by tenant and year in PostgreSQL. Reject an increment past the six-digit ceiling.
4. Persist the final invoice, snapshot, audit event, and replay receipt, then commit. A tenant-scoped unique invoice-number index protects against duplicate numbers.

Concurrent validation of the same invoice observes the committed result before it can allocate a second number. A successful replay returns its original receipt without allocating a number. A rolled-back validation rolls back the counter update; previously committed numbers are retained and never recycled by application operations.

This is a provisional annual sequence, not a claim of legally certified gapless numbering. Business and fiscal review must determine how to handle legal numbering series, backdating, year-end rollover, time zones, and reconciliation.
