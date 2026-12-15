# Customer and invoice screens

P4-C connects the React application to the existing customer and invoice endpoints. The browser uses the API's permissions, commercial feature state, concurrency versions and persisted totals. The backend makes the final authorization and financial decisions.

## Routes and modules

| Hash route | Page |
|---|---|
| `#/clients` | Portefeuille clients: server paging, reference/name search, active filter and API sorting |
| `#/clients/new` | Create a customer |
| `#/clients/{id}` | Customer details, versioned editing, status actions, new invoice and invoice history |
| `#/invoices` | Invoice list with server paging and customer, status, number and date filters |
| `#/invoices/new` | Free-form MAD draft with an active customer and up to 100 lines |
| `#/invoices/{id}` | Draft editing and validation, or the read-only validated invoice |
| `#/invoices/recovery` | Resume a previously submitted create or validation request |

`frontend/src/business/` holds customer and invoice screens, the API contracts, decimal helpers, replay state, and shared components. `AccessApp` still owns the session, tenant selection and existing platform routes. The tenant-and-route key discards the previous screen on a switch. Reads cancel on unmount; late responses do not update a new screen. Writes verify the current account and tenant again. On browsers supporting Web Locks, business writes and tenant changes serialize across tabs on that origin. The server still decides authorization and isolation.

## Permissions and conflicts

Customer rights use `clients.*` independently of invoicing. The UI requires an active customer and the applicable permission and effective implemented `INVOICING` entitlement for invoice mutations. Historical consultation requires `invoices.read`, including when the feature is disabled. A platform role alone grants no customer or invoice access. A denied request refreshes the session and feature state or prompts for a new login. Feature availability also refreshes on focus and on opening a different business route.

Stale edits retain their input and offer an explicit reload of the server version. Invoice validation is available on the saved draft view, displays the date, customer, confirmed amounts and finalization warning, and sends the displayed version. After success the screen retrieves the validated record and its snapshot. The validated view has no edit or delete action.

The invoice list uses the server's fixed date-descending sort. When customer reads are allowed, its bounded lookup resolves visible names in small batches. A user without `clients.read` can use a known customer UUID where an invoice permission permits selection; the API still checks that customer. Customer validation uses browser field limits and maps recognized server validation fields/messages to French field feedback; generic failures appear at form level. Backend stack traces are not rendered.

## Financial values

Inputs are invariant decimal strings on the wire. The editor accepts a single French decimal comma and normalizes it to a point without dropping digits. Integer-scaled comparisons check approved ranges and precision. It rejects malformed values or excessive precision and does not preview or submit totals. Read views format persisted strings with narrow nonbreaking thousands spaces, a decimal comma and `MAD`, without a floating-point conversion.

## Recover a financial request

Creation and validation record a randomly generated key before dispatch. The marker in origin-local storage belongs to the authenticated actor and tenant and includes an operation path and a request digest. A pending validation also retains its original concurrency version. A pending creation's body stays in that tab's session storage until a confirmed result or a definitive first rejection. Neither store contains credentials or authentication tokens.

After an uncertain outcome, use **Reprise de facture** to resend the same request explicitly. A refresh keeps the marker and the same-tab body. If the browser does not restore the original tab after a restart, enter the exact creation inputs again; the digest rejects different input under the pending key. A validation request can be reconstructed from the retained version. A missing or changed original payload cannot silently start a new financial operation. Reconcile unresolved requests with the historical invoice list and an authorized operator. The UI never retries a financial mutation automatically. An HTTP `500` is treated as uncertain.

For a non-idempotent draft edit, inspect the invoice after an uncertain response, then use the authoritative version before editing again. P4-C does not add a backend preview, offline queue or retention service.
