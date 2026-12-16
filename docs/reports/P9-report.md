# P9 — Invoice approval and extensibility

**Final acceptance: PASS for the isolated local POC.** All 28 new scenarios and 225 selected fresh regression cases have passing evidence. The final financial and isolation checks passed, and the matched performance probes showed no material ordinary-operation regression. This is not production approval.

## Baseline and implementation

Clean `main` matched published `origin/main` at P8 `65407129afde08eb525465d78af1f7bbea583139`. P0–P6 PASS, P7 CONDITIONAL PASS, and P8 local PASS are inherited evidence. The 365 functional cases and the P8 campaign were not rerun as a baseline. P8's ~49.5 successful operations/s, 116,712 invoices, 98,306 payments and 30-minute soak remain results from that fixture, not projections or P9 runs.

The new capability uses existing commercial configuration, RBAC, audit and tenant locking. The invoice keeps its original financial lifecycle and uses append-only approval events. A different tenant member approves a submission; an edit or policy version change can make that approval stale. Final validation checks the current policy before numbering. Revoking approval does not delete history; revoking `INVOICING` prevents both operations. [Design, exact thresholds and transitions](../architecture/invoice-approval.md).

| Environment | Evidence |
|---|---|
| Isolated P9 API / web | `http://127.0.0.1:6080` / `http://127.0.0.1:6090`, distinct `tms-p9-*` cookies, no published PostgreSQL port |
| PostgreSQL and migration | 18.7; `20261216132525_InvoiceApproval`, applied as migration login after verifying a source restore |
| Restore and upgrade | Exact count and content digests matched across eight relations: customers, invoices, lines, counters, payments, both receipt tables and audit. Source included 10,032 invoices, 9,000 payments and 27,573 audit records. |
| Grants | New event relation has forced RLS and runtime `INSERT,SELECT`; no existing tenant had an approval grant immediately after upgrade. Tenant A subsequently enabled at 10,000.00 MAD; B remains disabled. |
| Frontend and build | Locked .NET 10.0.405 restore and Release build; pinned Linux SDK API image; locked npm, strict lint and production frontend build passed |

## Acceptance scenarios

| ID | Result | Evidence |
|---|---|---|
| EX01 | PASS | Exact catalogue, dependency, mapping and unavailable delegation |
| EX02 | PASS | Independent thresholds and grants for A and B |
| EX03 | PASS | Nonpositive, malformed, excessive scale and JSON-number thresholds rejected |
| EX04 | PASS | 9,999.99 MAD follows ordinary validation |
| EX05 | PASS | 10,000.00 MAD requires approval |
| EX06 | PASS | 10,000.01 MAD requires approval |
| EX07 | PASS | Direct validation rejected; no number or validation receipt |
| EX08 | PASS | Separate approver creates one event/audit; invoice remains draft |
| EX09 | PASS | Ordinary invoice operator cannot approve |
| EX10 | PASS | Submitter with permission cannot approve own request |
| EX11 | PASS | Foreign approval read and approval mutation denied even with B temporarily entitled |
| EX12 | PASS | Platform has no implicit business approval access |
| EX13 | PASS | Explicit validation allocates number; original-key replay matches |
| EX14 | PASS | Same-TTC material edit invalidates prior approval without deleting history |
| EX15 | PASS | Approval/edit race does not make the new revision valid |
| EX16 | PASS | Concurrent equivalent approvals create one event and one audit |
| EX17 | PASS | Approval/validation race commits one numbered financial mutation |
| EX18 | PASS | Lower threshold changes policy; higher threshold can remove requirement |
| EX19 | PASS | Approval revocation preserves history and restores ordinary validation |
| EX20 | PASS | Invoicing revocation denies both commands; re-enable does not revive old policy |
| EX21 | PASS | Existing sessions cannot approve after permission or membership revocation |
| EX22 | PASS | No payment or number on either pending or approved drafts |
| EX23 | PASS | Validated invoice and posted payment immutability remain enforced by API/SQL |
| EX24 | PASS | Disabled tenant validates above threshold using old flow |
| EX25 | PASS | Verified source restore, identity-derived financial digests, forced RLS and grants |
| EX26 | PASS | Event actor, invoice, tenant, policy and revision match audit evidence |
| EX27 | PASS | Real React submit → approve → explicit validate → exact settlement |
| EX28 | PASS | Browser A→B→A hides foreign history/actions and restores the authorized record |

Local artifacts: `%LOCALAPPDATA%\Temp\opencode\tms-p9-6540712\ex-5b426f51\results.json`, `EX27-approved.png`, and `EX25-migration.json`. Migration tooling initially failed to load its target assembly on Windows; pinned Linux scaffolding succeeded without platform security changes. Raw artifacts and credentials are not Git deliverables.

## Regressions and performance

Fresh Linux SDK regressions: invoice unit **37/37**, invoice integration **59/59** (including real IV48 restart and IV49 in-transaction interruption/original-key recovery), access integration **32/32**, payment integration **55/55** for PY01–45 and PY49–58, commercial integration **33/33** across two attempts, and Playwright **9/9** (GI01–02, GI05–09, PU17–18). PY46–48 retain P5 evidence because they cover the unchanged payment outage path rather than approval. No assertions or timeouts were relaxed.

The first commercial run passed 24 cases and failed nine: its post-migration seed omitted the original P3 upgrade's test-action grants, and FM01 still assumed four catalogue records. The original grants were restored only on the disposable regression database; FM01 now asserts the exact five-code set. A first selective filter matched no tests and was not counted; the corrected selective run passed exactly the nine failed IDs. Payment browser recovery initially stopped in setup on a 10,000 MAD fixture invoice because approval was correctly enabled. PU17–18 passed unchanged with approval explicitly disabled for the legacy regression; the required Tenant A configuration was restored afterward. Original results, TRX files, and retries remain in local staging.

The bounded comparison reuses pinned k6 1.5.0 and P8 `workload.js`: same route shapes, one VU, six seconds excluded warm-up and 30 measured seconds over the deterministic 10,000-invoice fixture in the same project before/after migration. It compares ordinary detail and validation, then validation below an effective threshold. The additional `p9-approval.js` measures submit, approve, and approved validation on Tenant A with independent authenticated actors. The first pre-change validation probe had an overlength run ID; it was corrected and completed, with evidence kept separately. P9 does not repeat the P8 load campaign.

| Measured operation | Source / policy | Count | Successful ops/s | P50 / P95 / P99 (ms) | Errors |
|---|---|---:|---:|---:|---:|
| Invoice detail | P8 | 27 | 0.90 | 24.94 / 30.62 / 33.11 | 0 |
| Invoice detail | P9, disabled | 28 | 0.93 | 23.80 / 27.72 / 30.10 | 0 |
| Invoice validation | P8 | 27 | 0.90 | 25.90 / 52.17 / 59.44 | 0 |
| Invoice validation | P9, disabled | 26 | 0.87 | 22.70 / 25.94 / 30.76 | 0 |
| Invoice validation | P9, enabled but below threshold | 26 | 0.87 | 21.06 / 26.35 / 30.30 | 0 |
| Approval submission | P9, required | 25 | 0.83 | 43.45 / 65.83 / 70.78 | 0 |
| Approval decision | P9, required | 25 | 0.83 | 36.23 / 60.41 / 66.13 | 0 |
| Validation after approval | P9, required | 25 | 0.83 | 32.01 / 54.90 / 68.99 | 0 |

Ordinary P9 operations passed the documented regression gate: no material P95/P99 increase, at least 96% of matched throughput and zero errors. The above-threshold three-step sequence passed its separate latency gate with zero errors; 0.83/s is the rate of that sequential workflow, not maximum capacity or directly comparable to one ordinary command. Samples are too short to infer a speedup or production tails. The first above-threshold attempt produced no measured samples and is excluded; the replacement `post-approved-retry/summary.json` captured all three steps.

Final independent read-only inspection (`p9-final-integrity.json`) found 49 submissions, 44 approvals, zero event/audit mismatches in either direction, zero separation violations, zero duplicate invoice numbers and zero overpaid or nonvalidated paid invoices. All 15 tenant tables still use forced RLS; the new approval relation retains `INSERT,SELECT` for runtime. Tenant A is enabled at 10,000 MAD and B is disabled.

## Extensibility and open limitations

16 existing files modified, nine new files including this report, one additive migration and three new endpoints. Old invoice and payment payloads remain compatible; an additive permission appears in authorized RBAC lists. The commercial configuration API uses the same route and schema version with a new feature-specific optional decimal-string field; it still supports the existing integer test feature. The existing validation rule changes only when effective approval applies; invoice math, payment posting, numbering, recovery storage and the customer module's behavior do not change. The touch in customer code is a shared UI access type.

The main coupling is explicit: final validation asks the commercial policy if it needs a matching approval, and the approval history references invoice and membership identity. No workflow framework or tenant forks were needed. A two-developer team can maintain one build and migration pipeline, but should keep the policy transition tests, approval audit checks, and operational runbook together. There is no queue, delegation hierarchy, notifications, production admission, or P10 decision in this phase.

P9 verification used the published P8 checkpoint plus the P9 changes documented above. Publication includes only the reviewed implementation, migration, tests, benchmark tooling and documentation; raw evidence stays outside Git. No fixture database or volume was deleted, no earlier accepted fixture was migrated, and no P10 work was started.
