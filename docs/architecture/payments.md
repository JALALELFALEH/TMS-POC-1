# Manual payments

Use this contract to record a payment already received against one validated invoice. The method describes the transaction; no funds move. Never enter card details, verification codes, bank credentials, or other secrets in the reference or notes.

## API

Use an authenticated session with an active account, company, and membership. Prefix the following paths with `/api/v1`:

| Method and path | Permission | Success |
|---|---|---|
| `GET /payments` | `payments.read` | `200` payment page; optional `invoiceId` |
| `GET /payments/{id}` | `payments.read` | `200` posted payment |
| `GET /invoices/{id}/payments` | `payments.read` | `200` payment page for one invoice |
| `GET /invoices/{id}/payment-summary` | `payments.read` | `200` derived summary for a validated invoice |
| `POST /invoices/{id}/payments` | `payments.create` | `201` posted payment and `Location`, including on replay |

Both lists accept `page` (1–10000, default 1), `pageSize` (1–100, default 25), `paymentMethod`, and inclusive `fromDate` and `throughDate`. Results contain `page`, `pageSize`, `hasMore`, and `items`. Ordering is payment date descending, then UUID ascending. Offset pages can shift during concurrent posting.

Send the session antiforgery token in `X-CSRF-TOKEN` and a fresh [idempotency key](payment-idempotency.md) per intended posting. Example request:

```json
{
  "amount": "1500.00",
  "currency": "MAD",
  "paymentDate": "2026-04-15",
  "paymentMethod": "BankTransfer",
  "externalReference": "Receipt-42",
  "notes": "Manual entry"
}
```

Use `Cash`, `BankTransfer`, `Cheque`, `Card`, or `Other`. Optional reference and notes allow 100 and 500 characters respectively. The API rejects control characters, trims outer whitespace, and treats empty text as absent. Unknown fields, including supplied balances or statuses, fail validation. The response also includes `id`, `invoiceId`, `createdAtUtc`, and `createdByUserId`.

`paymentDate` is a business calendar date with no time zone. It must fall within 2000-01-01 through 2099-12-31 and on or after the invoice date. The POC permits future dates within that interval; they count immediately when posted. `createdAtUtc` records the database posting instant. There is no as-of reporting or closed-period policy.

Errors use Problem Details: `400` for invalid input, key, or CSRF; `401` for a missing session; `403` for denied access; `404` for missing or tenant-hidden resources; `409` for a draft, insufficient balance, or incompatible key reuse. A draft has no payment summary. See the Development OpenAPI document at `/openapi/v1.json`.

## Authoritative amounts

Amounts use positive, unsigned invariant decimal strings, up to 18 characters and two fractional digits. The API rejects excess precision, including trailing zeros. Responses use exactly two decimal places. The [invoice maximum](financial-calculations.md) of `199999999780000.00` fits both C# `decimal` and PostgreSQL `numeric(19,2)`. Only MAD is supported.

The summary returns `invoiceId`, `currency`, `invoiceTotal` (TTC), `totalPaid` (sum of committed postings), `outstandingBalance` (TTC minus paid), and `paymentStatus`. One database query reads the header and indexed aggregate. No payment data appears on the invoice detail contract.

| Condition | Status |
|---|---|
| Outstanding is zero, including a zero-total invoice | `Paid` |
| Positive TTC and no payments | `Unpaid` |
| Positive paid amount and positive outstanding | `PartiallyPaid` |

The invoice lifecycle remains `Draft` or `Validated`. A settled invoice accepts no further payment. No payment operation updates invoice headers, snapshots, lines, versions, or counters.

## Access and storage

The migration gives both permissions to built-in company administrators. The existing provisioning routine includes them for a new company's administrator. Other roles require explicit delegation within the grantor's own authority. New grants and assignments containing `payments.create` require effective implemented `PAYMENTS`, which depends on `INVOICING`. A payment below the remaining balance also requires effective implemented `PARTIAL_PAYMENTS`, which depends on `PAYMENTS`. With partial payments disabled, only the exact remainder is eligible, including after previous installments.

Revocation preserves historical records and assigned roles. `payments.read` alone controls payment history and summary independently of commercial grants. Posting returns its own result but grants no general read access. Platform status alone conveys neither permission.

`tmspro.payments` has a `(TenantId, Id)` primary key, restrictive composite invoice and creator-membership references, amount, currency, date, and method checks, and tenant-prefixed list and invoice indexes. `payment_idempotency` references one immutable payment per receipt. Both tables enforce row-level security (RLS) using the active transaction tenant, including for their migration owner. Writes also check the actor. EF filters fail closed without scope. The API supplies trusted actor and tenant settings; PostgreSQL settings alone don't authenticate an arbitrary SQL caller.
