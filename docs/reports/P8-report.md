# P8 — Performance and capacity assessment

**Final acceptance: PASS for the isolated local POC.** Both mandatory levels passed two comparable runs with the frozen latency and reliability thresholds. The supplemental scenarios finished, and the final financial, audit, idempotency and tenant integrity inspection found zero violations. This is not production admission; [P7 remains CONDITIONAL PASS](P7-report.md).

## Starting checkpoint and fixture

Clean `main` at published `f22ce240681d5edcf28a30759579bc4bbe45c17e`, verified directly against `origin/main` before changes. [P7 remains CONDITIONAL PASS](P7-report.md). The accepted 365 functional cases and targeted P7 security results are inherited evidence, not a replay. No production application, schema, financial or authorization changes were made. P8 uses isolated databases, loopback API `5980`, static production assets on loopback `5990`, and private PostgreSQL networks. Existing POC environments were not stopped, reset, backed up, or reseeded.

| Component | Actual specification |
|---|---|
| Host | Windows 11 Home Single Language, build 26300.10251; Intel Core 7 240H, 10 physical / 16 logical |
| RAM | 15,980 MiB visible, 4,199 MiB available at preflight |
| Storage | 512.1 GB NVMe SSD, 319.7 GB free at preflight |
| Docker | Desktop 4.95.0.242831, Engine 29.8.2, Compose 5.6.0; WSL 3.0.5.0 / kernel 6.18.58.1-1 |
| Limits | Docker VM 16 logical CPUs and 7.56 GiB RAM; no per-container CPU or memory caps on API/PostgreSQL |
| Database | PostgreSQL 18.7 Bookworm, image `sha256:e742a2668255221388004f3a42b6150a2103f5054ab3a4a93ae9e4f01e551c35`; max connections 100; fsync and synchronous commit on |
| Application | P7 source, Release, .NET SDK 10.0.405 and ASP.NET Core runtime 10.0.16; initial P8 build digest `sha256:c9d51b34b75972941abd41fe10ccfb088ca0f2161c6bd76217718a08dc5a76ca`; exact per-run image IDs in `config.json` |
| Browser / generator | Node 22.23.5, locked Playwright 1.65.0 and Chrome for Testing 158.0.8127.18; k6 1.5.0 Windows amd64, commit `7961cefa12` |
| Network / background | Generator, browser, Docker VM and app share one physical host. Traffic uses loopback and a Docker-internal DB bridge. Edge, Defender, OpenCode, other local apps and seven pre-existing containers were running at preflight; no other test suites were launched. Background CPU/memory and shared storage can bias tails. |

Current code: one shared Npgsql data source, 12 connections/process, five-second connect and command deadlines, 500 ms cancellation deadline. Application readiness has its own bounded probe (two-second DB deadline, three-second outer timeout). Earlier `53300` involved multiple test pools, not this one benchmark database. Previous outages showed both a clean recovery and stale fixture connections; a readiness response does not prove all pooled sessions recovered. Auth revalidates sessions and permissions per request; feature checks issue multiple database reads and writes hold tenant locks. Invoice numbering locks the tenant/year counter, and payment posting locks the invoice and original-key receipt. Invoice lists and customer search use bounded ordered offset pages; invoice detail loads lines; payment balance aggregates matching postings. No retention cleanup for receipts is implemented.

## Evidence and measurement status

Dataset seed `p8-20261215`; existing migrations through `20261215075045_PaymentEngine`. The successful L1 fixture used a restored backup of its freshly migrated fictional source and took **20.13 s** to generate 10,000 invoices (8,500 validated), 55,000 lines, 1,000 customers, 9,000 payments, 18,500 invoice receipts and 9,000 payment receipts. After `ANALYZE`, the database measured about 92.3 MB at smoke start. Earlier fixture attempts caught an unforwarded stdin script, a SQL alias error and deferred payment evidence missing tenant scope; no failing transaction was accepted. Those attempts and the first failed smoke login remain outside Git. The final generator supplied tenant-local context to deferred payment verification without disabling triggers or altering privileges. The fixture database before generation included physical growth from rolled-back attempts; it is not a pristine estimate of logical dataset size.

| Level | Tenants | Starting invoices | VUs | Measured duration | Requests/s | Successful ops/s | P50 | P95 | P99 | Unexpected error rate | Status |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| Smoke | 2 | 10,000 | 2 | 60 s | 1.85 | 1.85 | 24.86 ms | 67.38 ms | 186.58 ms | 0% | PASS |
| L1 run 1 | 2 | 10,014 | 20 | 600 s | 19.49 | 19.49 | 18.22 ms | 35.62 ms | 46.88 ms | 0% | PASS |
| L1 native repeats | 2 | 11,361 / 11,373 | 20 | 0 s | Not Measured | — | — | — | — | — | Invalid: generator terminated during both warm-ups |
| L1 Docker run 1 | 2 | 11,459 | 20 | 600 s | 19.53 | 19.53 | 17.27 ms | 32.75 ms | 38.31 ms | 0% | PASS |
| L1 Docker run 2 | 2 | 12,810 | 20 | 600 s | 19.68 | 19.68 | 7.56 ms | 17.04 ms | 98.12 ms | 0% | PASS |
| L2 Docker run 1 | 10 | 100,000 | 50 | 900 s | 49.53 | 49.53 | 6.36 ms | 14.13 ms | 27.13 ms | 0% | PASS |
| L2 Docker run 2 | 10 | 104,947 | 50 | 900 s | 49.51 | 49.51 | 6.74 ms | 14.54 ms | 27.85 ms | 0% | PASS |

The illustrated smoke was a fixture test, before EF command logging was reduced for primary measurements. It added 11 invoices, 6 validations and 6 payments. Post-run identity checks found zero overpayments, duplicate receipts/mutations, missing evidence, cross-tenant customer relationships, unexpected privileges or missing guards. Sampled PostgreSQL peak was 2 runtime connections, 0 sampled lock waits and 0 deadlocks. Sampled median/peak CPU in core-equivalents: API 10.1%/70.4%, PostgreSQL 1.9%/11.4%; respective working sets 126.5/142.0 and 250.6/251.8 MiB. These are not sustained-capacity measurements.

### L1 sustained run 1

11,696 successful requests in the measured window (one business request per completed operation), including 583 validations and 583 payment posts, or **1.94 successful financial writes/s**. The achieved shares matched the planned buckets to within 0.03 percentage points; history plus summary accounted for 15.00%. No unexpected errors, connection exhaustion, or deadlocks were observed. The full run, including warm-up, added 1,347 invoices and 670 payments. All identity, counter, privilege and guard checks passed. Both native repeat attempts received a termination signal (`k6` exit 105) before measurement, after 28 and 76 seconds. The API and database remained running without OOM or restart, and integrity passed. The termination source was not established. To make execution independent of Windows child-process lifetime, the subsequent comparable pair uses digest-pinned Linux k6 1.5.0 in Docker and must be analyzed separately: it shares the API's network namespace and does not traverse Windows port forwarding. An initial Docker smoke attempt failed at harness initialization because the seed file used CRLF; the parser was corrected without changing application behavior or thresholds. No prior database was reset.

| Endpoint | Requests | P50 ms | P95 ms | P99 ms | Expected conflicts | Unexpected errors |
|---|---:|---:|---:|---:|---:|---:|
| Customer list/search | 2,342 | 15.26 | 26.14 | 35.06 | 0 | 0 |
| Invoice list | 2,927 | 16.06 | 26.94 | 35.46 | 0 | 0 |
| Invoice detail | 1,751 | 15.95 | 27.18 | 35.99 | 0 | 0 |
| Payment history | 1,172 | 15.76 | 26.82 | 39.06 | 0 | 0 |
| Payment summary | 582 | 15.12 | 26.21 | 32.21 | 0 | 0 |
| Customer create | 585 | 19.49 | 32.09 | 43.75 | 0 | 0 |
| Invoice create | 1,171 | 26.70 | 44.73 | 61.54 | 0 | 0 |
| Invoice validate | 583 | 27.55 | 44.83 | 62.46 | 0 | 0 |
| Payment post | 583 | 29.08 | 47.64 | 66.64 | 0 | 0 |

| Component | Typical CPU | Peak CPU | Typical RAM | Peak RAM | Sampled disk I/O delta |
|---|---:|---:|---:|---:|---|
| API | 21.5% | 35.6% | 121.2 MiB | 124.6 MiB | No change at Docker reporting precision |
| PostgreSQL | 19.5% | 36.6% | 118.0 MiB | 125.1 MiB | ~2.46 MB written; no sampled read delta |
| k6 | 4.1% | 5.8% | Not Measured | 47 MiB | Not Measured |
| Host | Not Measured | 48% normalized | Not Measured | ≥3,412 MiB free | Not Measured |

PostgreSQL: peak 8 runtime connections (1 active sampled), 1 idle-in-transaction sampled, 0 lock-wait samples, 0 deadlocks, 0 temp bytes and approximately 28.9 MB sampled WAL growth. Database size after the first run: 95.7 MB. The two most expensive statements by cumulative execution time were membership/tenant resolution, about 7.94 s and 6.35 s across 13.5k calls each. Permission resolution was called 26.9k times. The deferred payment evidence check took 1.68 s across 670 calls (2.50 ms mean). Statement stats include warm-up; the observation identifies repeated work, not saturation or a reason to cache authorization. The pool did not approach its configured limit in the samples; acquisition waits were not separately instrumented in this run.

The two Linux k6 L1 runs passed all predeclared thresholds, at **1.95 and 1.97 successful financial writes/s**. The starting invoice count grew 11.8% between runs because writes were retained, not reset. Throughput differed by 0.8%; aggregate P95 differed by 15.7 ms and critical write P95s by at most 12.4 ms, below the frozen third-run rule (both >20% and >25 ms). Aggregate P99 increased from 38 to 98 ms; the second run had more host and DB CPU variability. This is not evidence of the root cause of tail jitter. Worst per-endpoint P95 across the two runs was 22.23 ms (reads), 35.35 ms (ordinary writes), 37.11 ms (validation) and 40.53 ms (posting). Their corresponding worst P99 values were 99.03, 131.33, 122.55 and 130.03 ms.

| Comparable L1 run | New invoices / payments, incl. warm-up | Peak runtime connections | Lock-wait samples / deadlocks | DB size after | Financial and scope checks |
|---|---:|---:|---:|---:|---|
| Docker 1 | 1,351 / 671 | 5 | 0 / 0 | 99.06 MB | All zero violations |
| Docker 2 | 1,354 / 677 | 8 | 0 / 0 | 102.25 MB | All zero violations |

For the Docker pair, API median/peak CPU was 22.1%/27.3% then 11.8%/45.6%, PostgreSQL 18.2%/31.3% then 10.9%/61.3%, and k6 4.6%/8.9% then 2.7%/11.9% (core-equivalents). The highest sampled working sets were 138.4 MiB API, 139.2 MiB PostgreSQL, 29.6 MiB k6. Host CPU peaked at 40%, with at least 3,669 MiB free, so neither run demonstrated host or generator saturation.

### L2 sustained run 1

L2 source restore passed; deterministic generation took **41.18 s** (fixture insertion, not application throughput). The measured fixture started with 100,000 invoices (84,988 validated), 549,930 lines, 89,986 payments, 9,996 customers and 585.3 MB on disk. The large-data seeder's transient audit index was removed before measurement; before/after integrity checks confirmed its absence.

Run 1 completed 44,575 successful measured operations, including 2,233 validations and 2,227 payment posts (**4.96 financial writes/s**). With warm-up included, it added 4,947 invoices and 2,473 payments. Run 2 completed 44,561 measured operations, including 2,232 validations and 2,227 postings (**4.95/s**), and added 4,947 invoices and 2,473 payments overall. Throughput differed by 0.03% and aggregate P95 by 0.42 ms; no third run was triggered. Both runs passed all identity and integrity checks. Understood workload growth between repeats was 4.95% of the starting invoice count. Maximum stored volume at the end of mandatory load: **109,894 invoices**.

| Endpoint | Requests | P50 ms | P95 ms | P99 ms | Conflicts / errors |
|---|---:|---:|---:|---:|---:|
| Customer list/search | 8,914 | 6.39 | 10.10 | 11.86 | 0 / 0 |
| Invoice list | 11,146 | 5.84 | 8.63 | 9.96 | 0 / 0 |
| Invoice detail | 6,688 | 5.62 | 8.28 | 9.55 | 0 / 0 |
| Payment history | 4,456 | 5.64 | 8.39 | 9.66 | 0 / 0 |
| Payment summary | 2,228 | 5.51 | 8.18 | 9.34 | 0 / 0 |
| Customer create | 2,228 | 7.59 | 11.37 | 24.42 | 0 / 0 |
| Invoice create | 4,455 | 11.11 | 15.36 | 27.15 | 0 / 0 |
| Invoice validate | 2,233 | 11.36 | 15.65 | 30.52 | 0 / 0 |
| Payment post | 2,227 | 24.18 | 29.73 | 38.22 | 0 / 0 |

| L2 resource | Run 1 median / peak CPU | Run 2 median / peak CPU | Run 1 median / peak RAM | Run 2 median / peak RAM | Sampled write delta, run 1 / 2 |
|---|---:|---:|---:|---:|---:|
| API | 24.3% / 28.0% | 24.4% / 31.4% | 125.4 / 127.2 MiB | 134.8 / 137.6 MiB | No change at Docker precision |
| PostgreSQL | 21.8% / 28.8% | 22.9% / 32.1% | 675.8 / 686.0 MiB | 737.5 / 748.7 MiB | ~610 / 620 MB |
| k6 | 4.2% / 6.1% | 4.6% / 6.3% | 47.6 / 53.4 MiB | 47.4 / 53.3 MiB | Not Measured |

| L2 PostgreSQL | Peak runtime connections | Lock-wait samples / deadlocks | Cached block hit rate | WAL delta | DB size after |
|---|---:|---:|---:|---:|---:|
| Run 1 | 7 | 1 / 0 | 99.7% | ~180 MB | 602.5 MB |
| Run 2 | 6 | 1 / 0 | 99.8% | ~183 MB | 619.8 MB |

Run 2's worst endpoint P95s were 10.89 ms for reads, 15.78 ms for ordinary writes, 16.33 ms for validation and 30.62 ms for payment posting. Host CPU peaked at 50% across the pair; minimum free RAM was 2,536 MiB. No temp file growth, connection exhaustion, or deadlocks were observed. Connection acquisition delay was not independently instrumented; the sampled peak is not a hard upper bound.

End-of-run relation/index sizes (decimal MB): invoices **43.6/57.8**, lines **75.4/79.4**, payments **13.5/26.3**, audit **63.3/16.6**, invoice receipts **137.4/50.0**, and payment receipts **16.5/20.6**. The stats showed autovacuum on all six of these relations. Cumulative PostgreSQL temp files included fixture/setup work; the measured L2 windows added none. Receipt growth is material even without accounting integrations and needs a production retention policy that preserves uncertain-outcome recovery.

The first L2 browser invocation completed its UI milestones but closed Playwright before asynchronous response-size capture finished. That attempt is not accepted. The harness now drains request capture before closing the browser. The replacement passed all eight milestones with 88 API captures and zero capture errors, finishing between L2 run 2 and the next load scenario. Cold login view was 356 ms; invoice list 84 ms; invoice detail with balance 77 ms; payment history 46 ms; tenant switch plus list 179 ms. Bounded pagination assertions passed. Both the original and replacement evidence were retained.

Before L1 sustained traffic, the API race test verified consecutive same-year numbers on different invoices, one winner validating the same draft, one 1,500 MAD winner against a 2,000 MAD balance, one committed payment for concurrent equivalent same-key requests, and denied reads of those tenant records in the other active tenant. The following SQL check exercises receipt and audit identity and counter consistency. At L1, the production browser assets were **298,871 B JS** and **8,115 B CSS** uncompressed. One cold localhost browser probe measured: login view 523 ms, login/dashboard 293 ms, tenant selection 116 ms, customer list 87 ms, invoice list 107 ms, invoice detail with balance 155 ms, payment history 96 ms and tenant switch plus list 190 ms. Bounded list pages and a single cumulative long task were observed. These are individual UI measurements, not percentiles or WAN estimates.

### Single-user reference on L2

Nine probes, each with one VU, 5 s excluded warm-up and 30 s measured. All passed without conflicts or unexpected errors. The SQL column counts runtime-user PostgreSQL statement executions per **entire probe**, divided by **all** probe HTTP requests, including setup and warm-up. It is not a per-endpoint network round-trip count. Validation and posting probes prepare their own state through the API. The small request counts make these P99s directional. Body size is mean response characters; browser evidence separately captures wire body bytes.

| Endpoint | Measured requests | P50 / P95 / P99 (ms) | Mean body chars | Runtime SQL statements / HTTP requests |
|---|---:|---:|---:|---:|
| Customer list/search | 28 | 11.04 / 15.77 / 18.10 | 9,366 | 634 / 38 |
| Invoice list | 29 | 8.77 / 12.88 / 13.22 | 13,218 | 685 / 39 |
| Invoice detail | 29 | 7.85 / 10.10 / 10.74 | 1,872 | 685 / 39 |
| Payment summary | 29 | 6.98 / 9.68 / 10.41 | 168 | 685 / 39 |
| Payment history | 29 | 7.53 / 10.30 / 11.87 | 424 | 717 / 39 |
| Customer create | 29 | 10.18 / 12.69 / 13.77 | 391 | 784 / 39 |
| Invoice create | 28 | 13.40 / 15.72 / 16.24 | 485 | 1,114 / 38 |
| Invoice validate | 27 | 10.52 / 12.72 / 17.03 | 566 | 2,170 / 70 |
| Payment post | 27 | 24.73 / 29.11 / 30.92 | 333 | 3,226 / 102 |

### Arrival-rate probe

At 5 offered iterations/s for 60 measured seconds (eight VUs preallocated, no think time), the generator achieved **5.00 requests and successful business operations/s**, 32 successful financial writes (**0.53/s**), zero dropped iterations, zero unexpected errors and no integrity violations. P50/P95/P99 were **8.45 / 17.26 / 29.67 ms**. This passed the 4.9 ops/s minimum and ≤1% drops gate. The sampled k6 active-VU gauge was not informative for these short iterations; eight is the preallocated limit, not measured concurrency. This confirms offered-load tracking at 5/s only, not saturation.

### Hot tenant versus distributed

| Traffic, 20 VUs × 90 s each | Successful ops/s | Financial writes/s | P50 / P95 / P99 (ms) | Validation / posting P95 | Peak connections | Sampled lock waits / deadlocks |
|---|---:|---:|---:|---:|---:|---:|
| Weighted distribution across ten tenants | 19.67 | 1.94 | 7.87 / 15.19 / 29.13 | 16.33 / 30.95 ms | 4 | 0 / 0 |
| All targeted at the largest tenant | 19.63 | 1.94 | 8.53 / 25.89 / 30.38 | 16.18 / 32.10 ms | 5 | 0 / 0 |

Both passed with no errors, unexpected rejection or integrity violation. Concentration increased aggregate P95 by 10.7 ms but barely changed throughput (−0.2%), P99, or individual finance endpoints. This comparison combines lock contention with a shift to the largest dataset; it does not isolate lock cost or prove that a simultaneous unrelated tenant would be unaffected. The stress stages and exact finance races provide complementary evidence, not a max-capacity claim.

### Stress, spike and recovery on L2 data

| Scenario | Active VUs by stage | Achieved ops/s by stage | P95 ms by stage | P99 ms by stage |
|---|---|---|---|---|
| Progressive, 60 s/stage | 10 → 20 → 50 → 50 | 9.87 → 19.87 → 49.75 → 49.23 | 15.40 → 16.52 → 15.12 → 13.82 | 30.75 → 29.81 → 28.70 → 28.03 |
| Spike, 90/60/90 s | 10 → 50 → 10 | 9.86 → 49.80 → 9.74 | 15.41 → 14.27 → 15.79 | 29.65 → 28.96 → 29.74 |

The same 50 authenticated sessions were warmed before switching active VUs. Both scenarios passed with zero unexpected errors and integrity violations. Progressive stress showed no saturation or threshold breach at 50 active VUs; no higher active level is claimed. The spike returned to the low-load latency band in the next measured stage; run-level recovery time finer than that stage was not measured. Runtime connections peaked at eight for stress and **12 (configured pool limit)** for the spike, with no sampled lock waits, exhaustion or deadlocks. This is a reason to monitor pool acquisition under bursts, not to increase the limit blindly.

Recovery stopped **only the P8 API** with five authenticated readers active. Reads were 30 successful / zero failed before, zero / 30 during the planned outage, and 15 / five during the recovery window. Readiness returned **1.13 s after initiating the API restart**. The same PostgreSQL identifier and volume were verified, and PostgreSQL was never stopped. The operator discarded the committed payment response, then explicitly replayed its original key after recovery; history showed one posting and a zero balance. Two cross-tenant reads were denied while readers were active. The post-recovery identity, balance, evidence and privilege checks all passed. PostgreSQL outage/stale-pool recovery at P8 loads remains Not Measured.

### Soak

The 20 VU soak passed after **30 measured minutes** (two additional warm-up minutes). It sustained **19.76 successful ops/s**, including **1.98 financial writes/s**, at **8.21 / 15.96 / 30.75 ms P50/P95/P99**. Zero unexpected errors, API error/critical log entries, pool/connection timeout log entries, deadlocks, sampled lock waits, restarts, or OOM events were observed in the measured window. A sampled idle-in-transaction peak of one did not accumulate. There were up to six PostgreSQL runtime connections and two active ones. Sampled host CPU peaked at 39%; free RAM stayed at or above 2,647 MiB.

Docker API CPU and memory median/peak: **12.2%/15.3%** and **158/183 MiB**. PostgreSQL: **11.2%/20.0%** and **759/771 MiB**. k6: **2.6%/4.2%** and **30/35 MiB**. Sampled write deltas were about 4 MB API, 610 MB PostgreSQL, and 215 MB WAL; there was no sampled temp-file growth. As in L2, the load generator did not approach saturation. Frontend process resource use was not separately sampled; browser timings were obtained outside load.

`dotnet-counters` 10.0.750501 recorded 360 five-second samples in the measured window. Median managed heap after collection was **32.1 MiB** in the first ten minutes and **18.1 MiB** in the last ten; process working-set medians were 227.4 and 211.2 MiB respectively (the process working-set definition differs from Docker memory usage). Allocation was roughly **5.8 MB/s** at the median. GC recorded 1,645 gen-0, 83 gen-1 and six gen-2 collections, and **1.65 s** total pause time. Thread-pool queue and thread-count interval changes were −1 to +1, with no sustained buildup in these counters. Npgsql used at most two sampled connections, with at most six sampled idle, and two sampled executing commands; at most two HTTP requests were active in the sampled series. Median five-second-window server-side draft-creation P95 was **15.46 ms** in the first ten minutes and **15.72 ms** in the last ten. This is not a percentile pooled across the whole soak. The collector's ten-histogram limit means not all routes/instruments were retained; pool acquisition latency and managed exception rate were not separately measured. No progressive memory or latency degradation was demonstrated over 30 minutes; this is not a long-duration leak proof.

### Final integrity and evidence scope

| Level / scope | New invoices / new payments | Duplicate financial mutation | Overpaid or paid while unvalidated | Cross-tenant disclosure observed | Result |
|---|---:|---:|---:|---:|---|
| L1 Docker pair (including warm-up) | 2,705 / 1,348 | 0 | 0 | 0 | PASS |
| L2 Docker pair (including warm-up) | 9,894 / 4,946 | 0 | 0 | 0 | PASS |
| Soak (including warm-up) | 3,736 / 1,865 | 0 | 0 | 0 | PASS |

Final L2 fixture: **116,712 invoices** (93,379 validated), **566,642 lines**, **98,306 payments**, **210,091 invoice receipts**, **98,306 payment receipts**, **317,235 audits**, and **644.2 MB** on disk. This includes 100,000 seeded invoices and 89,986 seeded payments, distinct from API-created records. During the soak, database size grew by 13.25 MB; invoice receipts grew by 5,604 and payment receipts by 1,865. The final read-only SQL output in `soak/integrity-after.json` found zero violations across line rounding, header totals, numbering counters, duplicate records, cross-tenant relationships, identity-linked receipts/success audits, forced RLS, immutability guard enablement, and runtime grants. Explicit race and recovery assertions plus accepted P5/P7 evidence cover the financial rules; no business code was modified and unchanged tests were not rerun.

## Query analysis and optimization decision

Read-only post-L2 `EXPLAIN (ANALYZE, BUFFERS)` used the runtime role and transaction-local tenant context. The evidence lookup used its definer's migration role; neither role's grants changed. Plans are in `l1-plans.txt` and `l2-plans.txt` outside Git.

| Query or limit | Evidence | Change / before / after |
|---|---|---|
| Deferred payment evidence | Top L2 statement by cumulative execution: 22.36 / 23.95 s for 2,473 calls per run (9.04 / 9.69 ms mean). The audit lookup plan used a parallel sequential scan (~12.13 ms, 7,112 shared reads in the sampled plan). | No optimization required for L1/L2 thresholds. First database tuning candidate if this grows: a partial tenant/target/actor index for successful payment evidence, evaluated with a versioned migration and matched replay/immutability regressions. No after value. |
| Substring customer search | Tenant-filtered sequential scan and top-N sort, ~5.41 ms on representative large-tenant input. `%substring%` cannot use leading B-tree search on name. | No change. Evaluate trigram indexing only if search latency or read pressure justifies it. |
| Invoice list and filters | Page 3 unfiltered ~6.10 ms; index backwards plus incremental sort inspected 5,969 rows in a highly concentrated latest-date group. Date/status filter plan ~0.35 ms. | No change. Consider a mixed-direction `(tenant, date DESC, id ASC)` index and realistic deep-page tests if this dominates; analyze clustered dates separately. |
| Detail, payment and numbering lookups | Invoice+balance 0.20 ms; payment history 0.04 ms; receipt key 0.11 ms, indexed. Counter read 0.13 ms on a 30-row table. These plans do not measure lock acquisition on writes. | No change. Mixed load shows modest per-invoice posting cost and no deadlocks. |
| Access pipeline | Resolution and permission SQL is frequent; statement totals include repeated per-request and in-transaction permission reads. No endpoint loop/N+1 was identified in the bounded read paths reviewed. | No change; do not cache away immediate revocation. Instrument round trips before modifying the authorization pipeline. |

No application change or schema optimization was made. Consequently there is no after-optimization result, and the regression scope is the benchmark harness and explicit financial/integrity checks, not a repeat of 365 cases.

## Capacity and recommendations

400,000 invoices per 30-day month implies **0.154 invoice creations/s** averaged over the calendar, or **0.631/s** across 22 eight-hour business days. A purely illustrative 5× business-hours peak is **3.16 creates/s**; at the benchmark's 10% creation mix it implies roughly **31.6 business operations/s**, before differences in workflow and HTTP amplification. L2 recorded ~4.95 invoice creates/s, ~2.48 validations/s and ~2.47 payments/s, not a full monthly demand profile. Registered users are not active sessions or VUs.

| Capacity target | Measured or estimated | Result and limitation |
|---|---|---|
| Two-company launch | Measured | 20 VUs and ~19.6 successful operations/s for repeated 10-minute windows. Adequate for this mix, not proof of a production traffic forecast. |
| Ten-company growth | Measured | 50 VUs and ~49.5 operations/s for repeated 15-minute windows; final stored fixture reached 116,712 invoices after additional scenarios. No saturation at that load. |
| Thirty companies / 500,000 invoices | Not Executed | The supplemental stress probe uses L2 data, not L3 scale. At L2 the host had only ~1 GiB above the safety floor at its lowest sample; did not establish enough cache/memory headroom for L3 without affecting other services. |
| Hundred companies / 1,000 registered users | Not Executed | Future dedicated-host plan: build a 100-tenant, million-invoice fixture, resolve active-user and peak-arrival assumptions, repeat identical workload at stepped arrival rates, validate noisy-neighbor effects and audit-table growth before expansion. |
| 400,000 invoices/month | Estimated demand only | Under the illustrative assumptions above, the L2 creation rate exceeds the example 3.16/s peak. This does not cover month-end overlap, WAN or 24M stored rows. |
| 24 million stored invoices | Estimated storage only | Approximately 138 GB of primary database storage if line, payment, audit, receipt and index distributions remain similar. No tested latency or capacity at that volume. |

Storage estimate in decimal GB: the L2 seed grew the database by 575.6 MB (5.76 kB per historical invoice including related rows and indexes), implying approximately **0.59 GB at 100k (actual), 5.8 GB at 1M, 57.6 GB at 10M and 138 GB at 24M**. This is a first-order estimate, excluding retained WAL, backups, replicas, bloat and long-term retention changes. The controlled benchmark's newer one-line drafts are smaller than the seeded historical mix.

For initial sizing, start with one Release API and one PostgreSQL instance on a modest SSD-backed host (provisional 2–4 vCPU, 8 GiB RAM and 30–50 GB for primary, WAL and growth, with encrypted off-host backup storage). Confirm with production-equivalent HTTPS, restore drills and actual traffic before admission. Leave the 12-connection pool unchanged. Watch sustained CPU/IO wait, SQL and lock latency, pool utilization plus acquisition time, P95/P99, WAL/backup growth and storage free space. Reassess after sustained resource pressure or a worsening service-level trend, not at a fixed tenant count. Scale API replicas only with an explicit aggregate connection budget and shared production keys; consider pooling only after measured queue pressure, caching only for safe non-authoritative reads, replicas for demonstrated read pressure, and partitioning or background work for proven retention, audit or long-running maintenance problems.

## Executive assessment

1. **Initial launch:** Yes, the stack is adequate for the measured two-company workload. This is a local POC result, not a production SLA.
2. **Highest verified workload:** 50 active VUs, **49.53 successful ops/s** sustained for 15 minutes, corroborated at 49.51 ops/s. The short spike reached 49.80 ops/s; neither is a measured capacity ceiling.
3. **Highest stored volume verified:** 100,000 seeded invoices at L2 start; **116,712** at the final integrity check.
4. **First bottleneck:** No component saturated. The clearest scale-sensitive cost was the deferred payment evidence query against audit history. It is the first targeted database tuning candidate, not an observed launch blocker.
5. **Pooling:** The 12-connection pool was sufficient for the tested workloads. It reached 12 total during the spike without observed exhaustion; aggregate connection budgeting and dedicated acquisition metrics matter before scaling API replicas.
6. **Tenant contention:** Hot-tenant P95 rose, but throughput and financial P95s were close to distributed traffic and no lock waits were sampled in that comparison. The impact on a separate simultaneous tenant was not quantified.
7. **Financial integrity:** Preserved under invoice numbering and payment races, idempotent replay, outage recovery and sustained load.
8. **RLS:** Forced policies remained enabled; scope and cross-tenant checks passed, including denied reads while authenticated traffic was active. No leakage was observed.
9. **React:** Production assets remained responsive in localhost probes against the L2 dataset, with bounded pages. WAN and mobile performance remain unverified.
10. **Infrastructure:** No new service or distributed component is justified by these results.
11. **Production risks to test:** Wire latency and ingress/TLS, real peaks and deep pages, noisy neighbors, PostgreSQL interruption and pool recovery at load, backup/restore under growth, and audit/idempotency storage retention.
12. **Technology decision:** Results support continued use of ASP.NET Core, React and PostgreSQL for the measured launch and growth envelope.
13. **Architecture:** No measured reason to reconsider the modular monolith or shared RLS database. Reassess only when larger, production-like tests show pressure. P7 controls and subsequent P9/P10 decisions remain independent.

[Reproduction and frozen safety gates](../../benchmarks/README.md). Raw evidence: `%LOCALAPPDATA%\Temp\opencode\tms-p8-f22ce24` and `tms-p8-l2-f22ce24`. The benchmarks ran against application checkpoint `f22ce240681d5edcf28a30759579bc4bbe45c17e`; P8 publication contains only benchmark tooling and documentation. Raw evidence, credentials, databases and volumes remain outside Git. No P9 or P10 work.
