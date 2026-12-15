# P4-B financial calculations

This specification defines the backend's free-form invoice arithmetic and the decimal contract for API clients. Values and rounding are technical POC decisions, not a Moroccan tax or accounting policy.

## Approved inputs and storage

| Field | Allowed values | PostgreSQL type |
|---|---|---|
| Quantity | `0.001`–`999999.999`, at most three fractional digits | `NUMERIC(9,3)` |
| Unit price excluding tax | `0`–`999999.9999`, at most four fractional digits | `NUMERIC(10,4)` |
| Tax rate in percent | `0`–`100`, at most two fractional digits | `NUMERIC(5,2)` |
| Line and invoice totals | Nonnegative, exactly two decimal places | `NUMERIC(19,2)` |

An invoice has from one to 100 lines and uses MAD. Reject negative inputs, zero quantity, excessive precision (including trailing fractional zeros beyond the field's limit), amounts beyond the field bounds, and unsupported currency before calculating or writing any number. PostgreSQL's numeric scale coercion is not an input validator.

At maximum quantity and price, one rounded line has `999999998900.00` HT. At 100% tax, that line has `1999999997800.00` TTC. The maximum invoice TTC for 100 such lines is `199999999780000.00`. This fits C# `decimal` and `NUMERIC(19,2)`; it exceeds the P4-A proposal's `NUMERIC(16,2)` ceiling of `99999999999999.99`.

## Calculation

Use C# `decimal` throughout. HT is the amount excluding tax, TVA is tax, and TTC is the amount including tax.

1. Line HT = round(quantity × unit price HT, two places, midpoint away from zero).
2. Line TVA = round(line HT × tax rate ÷ 100, two places, midpoint away from zero).
3. Line TTC = line HT + line TVA.
4. Invoice HT and TVA are sums of their line amounts. Invoice TTC is the sum of invoice HT and TVA.

Calculate and persist all amounts on drafts. Recalculate and verify persisted amounts before validation. Tax uses each already-rounded line HT. Aggregation adds line amounts without rounding them again. A caller cannot provide authoritative totals.

## JSON decimal contract

Send financial values as JSON strings in invariant base ten, with ASCII digits and an optional decimal point followed by fractional digits. Signs, exponent notation, separators, whitespace and JSON numbers are outside this contract. Input scale is field-specific; output monetary totals have two digits after the point. In TypeScript, keep these values as strings throughout input, transport and display. Do not use `Number` or `parseFloat` for authoritative calculations. A future preview uses the backend's rules.

## Verification vectors

| Quantity | Unit price HT | TVA rate (%) | HT | TVA | TTC |
|---:|---:|---:|---:|---:|---:|
| `3` | `1250` | `20` | `3750.00` | `750.00` | `4500.00` |
| `2.375` | `125.4567` | `20` | `297.96` | `59.59` | `357.55` |
| `1` | `10.0050` | `20` | `10.01` | `2.00` | `12.01` |
| `1` | `0.0500` | `10` | `0.05` | `0.01` | `0.06` |
| `2` | `100` | `0` | `200.00` | `0.00` | `200.00` |
| `3` | `0` | `20` | `0.00` | `0.00` | `0.00` |

Three separate `0.05` HT lines at 10% give invoice HT `0.15`, TVA `0.03`, and TTC `0.18`. Rounding tax once on the aggregate HT would give TVA `0.02` and is outside the approved method.

## Differences from the P4-A proposal

P4-B supersedes the earlier quantity ceiling of `100000.000`, unit price ceiling of `9999999.9999`, four-place tax rate, optional draft totals, and `NUMERIC(16,2)` amount columns. The original formulas and invariant string strategy still apply. The earlier proposal's 50-versus-51-line ceiling example does not apply to the approved bounds. The full approved range of up to 100 lines fits the P4-B storage types.

The POC does not decide statutory tax rates or exemptions, invoice reporting, fiscal rounding rules, general-ledger accounts, currency conversion, accounting retention, or compliance with local invoice law.
