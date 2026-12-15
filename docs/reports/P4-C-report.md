# P4-C verification report

**Final status: PASS for the isolated local POC.** All 28 Playwright scenarios and all 209 backend tests passed on the accepted runs, with no skipped cases. Locked installs, lint, builds, and P0 outage/recovery passed. The UI creates and edits real customer records, converts free-form invoice drafts into validated invoices, displays authoritative amounts and snapshots, and recovers lost financial responses with the original idempotency key.

## Baseline and environment

- Workspace: `C:\Users\DELL\Desktop\TMS-PRO-POC-01`, `main`. The reviewed P4-B work was checkpointed locally at `4ea8823d6cd3f93860cb28a168b3764a08fd9fb8` (`feat: implement transactional invoice engine with financial integrity`). The preceding P4-A checkpoint is `82d4f603a9b41d93d7e59c30dafd88660f66a1c8`.
- Rechecked the P4-B accepted TRX files: 37 unit, 59 invoice and 113 prior integration tests passed. Reviewed the 12-connection pool settings and same-transaction enlistment of diagnostic records. The authorized indentation edit remains in the checkpoint. The checkpoint included no local secrets, dumps, keys or TRX artifacts.
- [IV44 supplemental verification](P4-B-IV44-supplement.md): all five targeted repetitions passed against the accepted image with unchanged test assertions, concurrency and timeout.
- The original frontend/API remain on `5173`/`5180`; the accepted P4-B API remains on `5480`. P4-C uses `5490` → `5481`, a separate Development API using the accepted image, separate PostgreSQL and keys. The verified P4-B backup was restored into the new project before explicit migrations through `20261214190241_InvoiceEngine`. PostgreSQL publishes no host port. No backend source or dependency version changed in P4-C.

## Implementation and builds

See [frontend integration](../architecture/p4c-frontend-integration.md) for routes, components, decimal handling, access controls and manual recovery. See [P4-C operations](../architecture/p4c-operations.md) for ports, fixture setup, cookie mapping and test commands.

- Backend locked restore against the local package cache and Release build passed without warnings or errors.
- Locked frontend `npm ci`, strict lint, TypeScript and production Vite build passed in an ignored staging copy. The original frontend's installed dependencies were retained.
- The first lint run found a Fast Refresh rule violation where hooks and components shared a module. Splitting those exports resolved it.
- The initial browser run passed UI01 and UI02, then stopped at UI03 because the native select did not expose the expected exact accessible label. The select now declares its accessible name. That run used the accepted P4-B API before the dedicated P4-C API was provisioned; its single additional tenant fixture was deactivated through the platform API. Earlier results remain under `.git/p4c/browser-first`.

## Playwright acceptance

All 28 scenarios passed on the final UI. The first complete isolated run remains under `.git/p4c/browser-run2/`. The accepted repeat, including the final French shell labels and draft-edit recovery controls, is recorded in `.git/p4c/browser-final/results.json`.

| ID | Result | Evidence |
|---|---|---|
| UI01 | PASS | Browser sign-in and enterprise selection; `/auth/me` returned tenant A. |
| UI02 | PASS | Next page sent `page=2` to the customer list endpoint. |
| UI03 | PASS | Reference, active filter and sort sent to the server; inactive filter shows an empty state. |
| UI04 | PASS | Browser customer creation returned `201` and opened the saved customer. |
| UI05 | PASS | Customer details and edit matched a subsequent API read. |
| UI06 | PASS | A stale edit showed a conflict, retained its draft input and loaded the current phone on explicit refresh. |
| UI07 | PASS | Customer deactivation required confirmation; reactivation restored the active status. |
| UI08 | PASS | Unauthorized create page denied access; direct mutation returned `403`. |
| UI09 | PASS | Customer details opened invoice creation with the active customer preselected. |
| UI10 | PASS | A standalone draft saved without an operational document. |
| UI11 | PASS | Excess quantity precision was flagged; invoice row count was unchanged. |
| UI12 | PASS | Adding and removing line controls persisted the final two lines. |
| UI13 | PASS | French display matched the persisted API total of `4500.00` MAD. |
| UI14 | PASS | A saved draft change recalculated to `3000.00` MAD; validation was hidden while editing. |
| UI15 | PASS | A stale draft update showed conflict and refreshed to the new authoritative date. |
| UI16 | PASS | Explicit confirmation validated the saved draft. |
| UI17 | PASS | Final number and original billing snapshot survived a subsequent customer rename. |
| UI18 | PASS | The validated screen had no editing or validation action; direct PATCH returned `409`. |
| UI19 | PASS | Duplicate submission produced one HTTP request, one PostgreSQL invoice, one audit event and one receipt. |
| UI20 | PASS | Playwright dropped the response after a genuine `201`. Reload and manual same-key replay returned the same result; PostgreSQL still had exactly one invoice, audit event and receipt. |
| UI21 | PASS | Revocation during the same session caused mutation `403` and refreshed access state. |
| UI22 | PASS | Historical invoice remained readable with mutation entitlement revoked. |
| UI23 | PASS | Removing `invoices.read` denied the existing browser session on the next lookup. |
| UI24 | PASS | A delayed real tenant-A result could not populate the new tenant screen. |
| UI25 | PASS | Foreign invoice and customer direct reads returned `404`. |
| UI26 | PASS | The unscoped platform administrator had no invoice access. |
| UI27 | PASS | Stopping the isolated P4-C API produced a French error with no PostgreSQL write; one draft saved after recovery. |
| UI28 | PASS | Platform overview, logout, keyboard focus and both directions of cookie isolation passed. |

## Backend regression

All six suites were rerun serially in the dedicated backend fixtures. Unused access/feature fixture APIs were stopped before the customer suite. The full invoice suite and the four prior integration suites were checked by test ID; the separate five-run IV44 supplement is not counted in this table.

| Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Financial unit tests | 37 | 0 | 0 |
| Invoice integration, IV01–IV59 | 59 | 0 | 0 |
| Tenancy, MT01–MT20 | 20 | 0 | 0 |
| Access, AU01–AU32 | 32 | 0 | 0 |
| Feature management, FM01–FM33 | 33 | 0 | 0 |
| Customers, CL01–CL28 | 28 | 0 | 0 |
| **Total** | **209** | **0** | **0** |

Fresh TRX files are under `.git/p4c/backend/`. The regression outage also interrupted validation with HTTP `500`, preserved the original PostgreSQL identity and volume, and repeated the same-key recovery check in IV49. Liveness and system status returned `200`, and readiness returned `503` during the interruption.

## P0 and recovery

During a real stop of only the P4-C PostgreSQL container, liveness and system status remained `200` and readiness returned `503` with `{"status":"unhealthy"}` on `5481` and through `5490`. The original `5180` API and `5173` proxy returned `200` throughout. Restart preserved the same P4-C database system identifier and volume; all three P4-C probes returned `200`. A fresh login through `5490` returned `204`, followed by an authenticated customer read `200`, without restarting the API for this probe. The detailed log is in `.git/p4c/browser-final/p0-recovery.txt`.

## Screenshots

Playwright captured these images from the real application with fictional fixtures. They are local artifacts outside tracked source files.

- [Customer portfolio](../../.git/p4c/browser-final/portefeuille-clients.png)
- [Customer portfolio at mobile width](../../.git/p4c/browser-final/portefeuille-mobile.png)
- [Invoice editor and precision feedback](../../.git/p4c/browser-final/saisie-facture.png)
- [Validated invoice and immutable billing snapshot](../../.git/p4c/browser-final/facture-validee.png)
- [Invoice history with commercial entitlement revoked](../../.git/p4c/browser-final/historique-factures.png)

## Limitations and delivery

- Invoice-list sort is the fixed server contract. When a role cannot read the customer directory, names cannot be resolved from that directory; the UI shows the invoice customer identifier. No backend endpoint or contract was added.
- Recovery has no automatic retries. A creation whose original tab data cannot be recovered requires re-entering its exact input or reconciliation with an authorized operator. A draft edit without a confirmed outcome requires reloading the server version. The technical POC does not supply a financial records retention policy.
- The existing platform and access panels retain their prior functionality and may retain English labels. The P4-C business interface uses French labels, associated inputs, native keyboard interaction, focus outlines, accessible states, and responsive tables. The browser fixture's keyboard and mobile checks are not a comprehensive accessibility audit.
- The pool and outage limits carried over from P4-B remain listed in the [supplemental report](P4-B-IV44-supplement.md). No invoice formula, authorization rule, backend transaction, or schema changed in P4-C.
- P4-C adds no financial scope beyond frontend customer/invoice integration. `main` contains the one local P4-B checkpoint ahead of its tracking branch. P4-C changes remain unstaged and uncommitted; nothing was pushed and P5 was not started.
