# Recover a payment request

For each intended payment, generate an opaque high-entropy `Idempotency-Key` of 16–128 ASCII letters, digits, or `._~-`. Keep the key and request together until you have a confirmed outcome.

1. If the response is lost or returns `500`, treat the result as unknown. Don't create a replacement key.
2. Restore database connectivity and verify authenticated reads. Sign in as the same actor in the same company.
3. Submit the same invoice and equivalent request with the original key and a current CSRF token. A committed receipt returns the original `201`, location, and immutable payment. If no receipt committed, the request must pass every posting check again.
4. On a conflict, compare the original request and authorized history. On denied access, reconcile with an authorized operator. Don't retry automatically.

The `payment_idempotency` table scopes `payments.create` separately from invoice operations. Its key is `(TenantId, ActorId, Key)` with case-sensitive key comparison. SHA-256 covers version 1, invoice UUID, two-place amount, currency, method, business date, trimmed reference, and trimmed notes. Equivalent decimal spellings match. Other valid payloads under the same key conflict. Keys don't deduplicate across different actors.

The receipt stores the immutable payment ID and whether the original request required partial entitlement. This prevents a partial replay from being reclassified against a later balance. The API checks current posting rights and grants before returning a result. A replay never posts or writes another success event. No receipt cleanup runs in the POC.

The `payment.create` success audit records actor, tenant, payment target, invoice, amount, currency, UTC time, correlation ID, and outcome. It excludes notes, external references, and instrument information. Denied authenticated requests use the existing denial path. Payment, audit, and receipt commit together. See [transaction order](payment-concurrency.md).
