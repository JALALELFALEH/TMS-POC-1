# P4-B financial idempotency

Send an `Idempotency-Key` on invoice creation and validation. Generate an opaque, high-entropy key for each intended operation. If a response is lost, retry with the same key and equivalent request. In particular, a validation retry must keep the original invoice ID and expected version, even if the first attempt committed.

PostgreSQL scopes receipts to the tenant, authenticated actor and operation. Fingerprints use SHA-256 over a versioned canonical form. For creation, the normalized currency, date, customer and ordered line inputs identify the request. For validation, the target invoice ID and expected version identify it. Alternate accepted decimal spellings for the same value produce the same fingerprint.

Authenticate and authorize the caller, establish the tenant transaction, and verify the current mutation entitlement before reading a receipt. A matching receipt returns the original successful status and result, without generating a second audit event or updating the counter. A receipt with a different fingerprint returns `409`. A tenant or actor cannot retrieve another tenant's or actor's receipts.

The existing tenant write lock serializes concurrent same-tenant requests. Receipt uniqueness supplies an additional database safeguard. Invoice state, numbering, successful audit events and receipts commit together. Failed operations leave no success receipt. No retry happens automatically in the API.

## Recover from a lost response

- If the operation failed before commit, a retry with the same key can perform the operation.
- If the database committed before the client lost the response, a retry returns the committed receipt.
- If commit status is uncertain, retry with the same key rather than submitting a new operation. The client still needs a valid session, membership, permission, and entitlement.

Keep successful receipts throughout the POC. The P4-A proposal of a 72-hour expiry is superseded by this retention choice. Before production, define receipt retention alongside reconciliation, privacy, backups, and the period during which clients may retry. Removing a create receipt can make a subsequent identical request create another draft.
