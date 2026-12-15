# P4-B supplemental IV44 verification

On 2026-12-15, five separate Linux SDK VSTest invocations each selected exactly IV44 from the accepted invoice test assembly. They ran serially against API image `sha256:f32d024d4b89230a9e0579549ea8cc89dd7e97199d0fb360fbbe33db38c6d4ce` on the isolated P4-B database. The test's concurrent requests, timeouts, assertions, and API settings were unchanged.

| Repetition | Result | Duration | Local evidence under `.git/p4c/iv44/` |
|---|---|---:|---|
| 1 | PASS | 11.23 s | `iv44-1.trx` |
| 2 | PASS | 3.20 s | `iv44-2.trx` |
| 3 | PASS | 3.65 s | `iv44-3.trx` |
| 4 | PASS | 6.27 s | `iv44-4.trx` |
| 5 | PASS | 6.05 s | `iv44-5.trx` |

All five selected cases passed without failures or skips. The earlier failed runs and diagnoses remain in the [P4-B report](P4-B-report.md); their TRX artifacts remain under `.git/p4b/`.

The P7/P8 follow-up still includes load validation of the 12-connection per-process cap and five-second application connect/command timeouts; stale pool behavior after an outage (the fixture restarted its isolated API); same-tenant write contention; pinned Docker source-build reproducibility; and retention cleanup for idempotency records.
