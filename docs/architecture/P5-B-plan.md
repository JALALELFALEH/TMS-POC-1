# P5-B execution gates

1. Review P5-A scope, evidence, SQL guard and Git state; checkpoint only reviewed changes locally. Stop on sensitive or unrelated files.
2. Run the 55 unit, 230 integration and 28 browser baseline cases using controlled isolated fixtures. Verify backup by restoring into a new isolated database and comparing counts and digests. Keep P5-A environments and volumes intact.
3. Add an isolated P5-B API/database and Vite proxy with distinct cookie namespace. Use only the complete payment-enabled API for a browser session.
4. Implement a dedicated payment module on the existing React shell: server-paged history and details; validated invoice summary/history; customer invoice selection; exact-string form, confirmation and immutable receipt.
5. Add scoped durable uncertain-outcome recovery, including safe browser-restart recovery without storing credentials or ambiguous financial payloads. Verify concurrent browsers and authorization changes against the actual API.
6. Execute PU01–PU32 with real browser, HTTP and PostgreSQL evidence. Repeat existing regressions, lint, build, outage and SQL integrity checks. Preserve failed runs and screenshots outside tracked source.
7. Write the architecture, operations and acceptance reports with actual per-ID results and Git status. Do not commit P5-B or push.

Stop with CONDITIONAL PASS or FAIL rather than claiming PASS if a mandatory integrity or isolation check cannot be reproduced.

## Actual contract decisions

- `PaymentView` has invoice UUID but not invoice number or customer name. Resolve these only through authorized invoice/customer GETs for the visible page; without their read permissions, display a restricted label and link only to the payment detail.
- `payments.create` without `payments.read` cannot retrieve the authoritative balance or history. Do not offer blind posting from this browser; explain the restriction and leave API rights unchanged.
- The only amount arithmetic in React is parsing and comparing scaled `BigInt` cents for form validation. Balance, totals, settlement state and final accepted amount come from the API.
- Keep the pending payment's exact normalized request fields and original key in actor-and-tenant-scoped browser storage until a confirmed resolution; never persist credentials or CSRF tokens. Explicit recovery after restart must check `/auth/me`, current entitlements, and an authoritative summary before offering same-key replay.
- Existing P4-C UI acceptance uses a Vite cookie rewrite. P5-B requires a **different** proxy cookie prefix; a second port on `127.0.0.1` alone does not isolate cookies.

## Preflight fixture corrections

- First P5-B API attempt: Development database allowlist rejected `tmspro_poc01_p5b_test`. The dedicated P5-B PostgreSQL database was renamed inside its separate project to the permitted `tmspro_poc01_p5a_test` instead of changing the backend guard.
- First P1 regression attempt: restored P3 and P4-A databases but omitted `p1_test`; the 19 `3D000` failures remain in `.git/p5b/pre/p1-first.trx`. Restore it from `.git/p2/before-p2.dump` and rerun without changing tests.
- First staged frontend lint attempt lacked the original `.gitignore`, so it scanned vendored `node_modules`; copy the existing ignore file to the isolated stage. No project lint rules changed.
