# Browser payment integration

P5-B extends the existing French React shell; no browser component calculates an authoritative financial balance. The same complete P0–P5-A API serves authentication, customers, invoices, features and payments through the P5-B Vite proxy. `frontend/vite.config.ts` rewrites only `tms-p5b-auth*` and `tms-p5b-csrf` to the backend cookie names; it strips every other incoming cookie. A port alone is **not** a cookie boundary on `127.0.0.1`. Existing P4-C proxy behavior is unchanged.

## Screens and source

| Route | Source | Capability |
|---|---|---|
| `#/payments` | `frontend/src/business/Payments.tsx` | Server-page/filter the authorized history, date descending then ID ascending. Visible page invoice/customer labels require independent read permissions. |
| `#/payments/{id}` | `Payments.tsx` | Read-only payment fields, linked invoice if allowed. |
| `#/payments/new?invoiceId={id}` | `Payments.tsx` | Invoice-scoped posting with fresh summary, method, MAD amount, date, reference, notes and immutable-posting confirmation. |
| `#/payments/new?customerId={id}` | `Payments.tsx` | Server-paged validated invoice picker restricted to that customer. No deposit or cross-invoice allocation. |
| `#/payments/recovery` | `Payments.tsx`, `paymentRecovery.ts` | Explicit original-key retry after uncertain execution. |
| `#/invoices/{id}` | `Invoices.tsx` | Validated invoices only: authorized authoritative summary, payment status, server-paged history and recording action. |
| `#/clients/{id}` | `Customers.tsx` | Authorized link to a customer-scoped invoice picker; existing customer features remain independent. |

The API payment page contains invoice UUID but **not** invoice number or customer name. The visible rows obtain those labels through independently authorized invoice and customer reads. If access is unavailable, show “Accès restreint” or “—”; never invent a number or request an unbounded list. Users with `payments.read` retain history after commercial revocation. Users with `payments.create` but without `payments.read` cannot retrieve the authoritative outstanding balance. The browser intentionally refuses blind posting for that role, without changing its API permissions.

`BusinessArea` gates create actions on effective implemented `PAYMENTS`, which depends on `INVOICING`; a smaller-than-remaining amount additionally needs effective `PARTIAL_PAYMENTS`. For validated invoice summaries, it checks `payments.read` independently of commercial features. No draft balance or payment action appears. All restrictions are usability hints; the backend rechecks identity, membership, permissions and grants.

## Amounts and validation

The backend accepts a positive MAD string with up to two fractional digits and returns canonical two-place strings. The form accepts plain digits or grouped French thousands separated by ASCII space, U+00A0 or U+202F, with comma or dot as decimal mark: `1 234,50` becomes `1234.50`. Invalid grouping, a third fractional digit, nonpositive values and values over the payment ceiling are rejected without rounding. Browser-only comparisons parse the canonical string to `BigInt` cents; no `Number` is used for money. The existing `mad()` formatter displays the backend-confirmed canonical strings. The browser never submits total paid, outstanding, or settlement status.

Dates are calendar-only `YYYY-MM-DD`, checked against the actual invoice date and inclusive 2000-01-01–2099-12-31 bounds. The method whitelist is Cash, BankTransfer, Cheque, Card and Other. Reference/notes enforce 100/500 characters and exclude control characters. No payment-instrument credentials, banking details or card numbers are requested. The browser cannot initiate a transfer.

Before confirmation, the form fetches a **new** authoritative summary; it never silently reduces an entered amount. The confirmation states invoice number, amount, method, confirmed outstanding balance, and immutability. Submissions use an in-flight guard and a single logical key. A backend conflict requires explicit balance refresh and a new confirmation. The posted payment ID and any updated summary or history are only displayed after backend confirmation.

## Uncertain outcomes

`paymentRecovery.ts` stores one pending logical payment per authenticated actor and tenant in browser `localStorage`: original UUID key, target invoice UUID and the minimal equivalent posting body. It stores no CSRF token, session cookie, password or secret; notes and external reference remain visible to other scripts on the same origin, so operators must not put sensitive information there. The scope is checked against `/auth/me` before and after posting. A tenant switch unmounts old requests and cannot show an old-tenant receipt.

A definitive validation or balance rejection releases the pending marker. Network errors, `500`, timeout, rate limiting, expired session, revoked authorization, and idempotency-key conflict **do not establish rollback**: the marker remains. On page refresh or browser restart, sign in as the same actor and select the same tenant to access the pending request. Inspect current history/summary when authorized, then explicitly replay the original key and exact body. A replay is subject to current backend authorization and original partial entitlement; no automatic retry runs. If the browser data is invalid or rights are revoked, stop and reconcile with an authorized operator rather than minting a new key. Changing tenant never imports another tenant's pending state. The backend, not browser storage, guarantees single posting and durable recovery.

No payment update/delete UI is provided. A correction would be a separate authorized append-only design, outside P5-B.
