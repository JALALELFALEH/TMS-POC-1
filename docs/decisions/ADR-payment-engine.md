# Record immutable payments separately from invoices

**Decision:** Keep manual MAD postings in the modular monolith. Link each posting to one validated invoice within the same tenant. Derive settlement from the immutable TTC and the indexed payment sum.

Updating a validated header would violate the invoice contract. A second mutable balance would require reconciliation and another consistency protocol. Instead, serialize writers on the existing invoice row and enforce the limit again through a restricted database function. Keep authorization and success evidence inside the existing tenant transaction.

The trade-off is an aggregate read and contention on a hot invoice. The two-company POC does not establish capacity at 100 companies or 400,000 invoices per month.

No posting can be edited, deleted, canceled, or reversed through the API. A future correction design would append a separately authorized, audited compensating record linked to the original payment. It would need its own idempotency, locking, effective-date, duplicate-reversal, and settlement rules. Preserve the original posting and invoice throughout.
