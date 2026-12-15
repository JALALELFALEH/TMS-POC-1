# Payment concurrency

Use this lock order when reviewing a posting or investigating concurrent requests. A row `CHECK` cannot protect a sum across multiple postings.

1. `AccessRequests.InTenant` begins the PostgreSQL transaction. A shared transaction advisory lock uses the same tenant key as exclusive role, membership, and tenant entitlement changes. Independent postings can proceed together. The server establishes the transaction-local actor and tenant and rechecks membership, permission, session, and effective features.
2. The API locks a hash of the tenant, actor, operation, and key until transaction end. A matching receipt ends the write path. A hash collision can delay an unrelated operation but cannot match a different receipt.
3. On a new request, `SELECT … FOR UPDATE` locks just the target tenant's invoice. The existing invoice grants permit this lock without a new update grant. The API issues a **separate** balance query after the wait. PostgreSQL `READ COMMITTED` gives it a fresh statement snapshot. It checks lifecycle, currency, date, remaining amount, and partial entitlement.
4. Runtime has no direct payment insert privilege. The volatile `tmspro.post_payment` function runs as the migration owner with a fixed `pg_catalog` search path and forced RLS. It requires `read committed`, checks the uncoerced numeric precision, locks the validated invoice, then sums payments in a separate statement before inserting. This protects the aggregate even if a runtime caller omits the API check. A snapshot fixed before the lock wait would be unsafe, so the function rejects other isolation levels.
5. The API appends the audit and receipt on the same connection. A deferred constraint trigger checks for matching evidence at commit. Rollback, cancellation before commit, and transaction completion release the locks. If the connection breaks during commit, follow [payment recovery](payment-idempotency.md).

For TTC 10,000 and paid 8,000, the first 1,500 posting leaves 500. A second waiting 1,500 request sees the first commit and fails. If the first rolls back, the second sees 2,000 outstanding. Different invoice rows don't share this exclusive lock. Global feature changes follow the existing policy: subsequent decisions observe committed changes; deactivation doesn't cancel work already authorized.

This uses the existing 12-connection application pool, five-second connection and command timeouts, and separate bounded health check. It establishes correctness for the local POC, not throughput or fairness under production load.
