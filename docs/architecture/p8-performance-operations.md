# P8 performance operations

## Frozen acceptance and safety gates

Sustained L1: 2 benchmark tenants, 10,000 seeded invoices, 20 VUs, 120 seconds excluded warm-up then 600 seconds measured. L2: 10 benchmark tenants, 100,000 seeded invoices, 50 VUs, 180 seconds excluded warm-up then 900 seconds measured. Two serial repetitions per level. A database is grown by the same workload between repetitions; the report states count drift. Do not compare runs with materially different starting states without using fresh, separately scoped fixture clones. Repeat a third time if aggregate or critical-endpoint P95 differs by more than 20% and 25 ms, or if only one run meets thresholds.

| Per-endpoint target | L1 P95 / P99 | L2 P95 / P99 |
|---|---:|---:|
| Reads | 200 / 400 ms | 350 / 700 ms |
| Ordinary writes | 500 / 1,000 ms | 800 / 1,600 ms |
| Invoice validation and payment posting | 750 / 1,500 ms | 1,200 / 2,400 ms |
| Unexpected error rate | <0.1% | <0.5% |

Financial, tenancy, deadlock and connection exhaustion thresholds are zero. An arrival probe offers 5 iterations/s with one business HTTP request per normal iteration, an achieved minimum of 4.9 successful operations/s and at most 1% dropped iterations. These are workload-probe targets, not a production service-level promise. Report successful financial writes separately. Interactive VUs think for 0.5–1.5 seconds; there is no implied registered-user-to-RPS conversion.

Stop the load generator if host available RAM falls below 1.5 GiB, output volume free space below 20 GiB, or sampled host CPU reaches 90% on three consecutive samples (roughly 30–45 seconds). Stop on financial/isolation failure, recurring timeouts or crashes, or material impact to unrelated services. Do not reset databases or alter accepted services. A P8 target must have a matching project/port and private database network. Docker CPU percentages are core-equivalents (100% is approximately one full logical CPU); host percentages are normalized by host capacity.

## Fixture and runs

See [benchmark README](../../benchmarks/README.md). The workload goes through HTTP auth, CSRF, explicit tenant selection and normal financial endpoints. VU credentials are fictional tenant operators, not platform administrators. Development HTTP is loopback-only with Release binaries; do not translate results into public HTTPS performance. Authentication remains limited to 20 attempts/minute per IP and is staggered during excluded warm-up. No commercial, RLS, audit, locking, or durability gates were changed.

Record first-run growth and the before/after integrity checks. Identity-level checks pair successful payments and invoices with their corresponding receipts and audit events; the financial concurrency harness additionally checks exact observable effects. A backup of each empty-finance fictional source is restored under a separate name in its own project and checked before generation. Actual benchmark scenarios never use the restoration database. Keep raw results, seeds, backups and container overrides outside Git.
