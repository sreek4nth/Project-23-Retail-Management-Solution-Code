# C1 Evidence: Multi-Variant Concurrent Sales In Opposite Order

Date: 2026-10-26
Branch: phase-c1-transaction-core (code commit 6cbe75b)
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16, database boutiquepos_c1, synthetic data only
Tenant: test-d (id 8296cea4-8436-4989-965b-31364d54f937)

## 1. Purpose

Check that sales containing two different variants, listed in opposite orders and submitted at the same time, do not deadlock or fail. The handler deducts stock in ProductVariantId order, whatever the order in the request.

## 2. Method

Tenant test-d was given a second variant (TD-001-L) and its stock was topped up (M 47, L 40). Twenty cash sales were then started back to back from one HttpClient with PostAsync: ten listing variant M then L, ten listing L then M, each 1 unit of each variant (grand total 1050). Counts, the sequence and the stock were read with psql before and after.

## 3. Observations

| Item | Before | After |
|---|---|---|
| Tenant sequence | 13 | 33 |
| Stock TD-001-M | 47 | 27 |
| Stock TD-001-L | 40 | 20 |
| sales, payments, payment_splits (each) | 38 | 58 |
| sale_items | 38 | 78 |
| invoices | 35 | 55 |
| sales_inventory_movements | 35 | 75 |
| inventory_ledger | 43 | 83 |

All 20 requests returned HTTP 200. Invoice numbers were INV-000014 to INV-000033 with no repeats and no errors.

## 4. Result

**Result:** Passed for the tested burst. Each variant lost exactly 20 units, each sale added two item rows and two movement and ledger rows, and no request failed.

## 5. Boundaries

- Single run. Requests were started back to back, but real overlap and any lock waiting inside the server were not measured.
- This test shows that no deadlock occurred. It does not prove the variant-ID ordering is what prevents one, because the same burst was not run against a version without ordering.
- Only two variants per sale were tried. Larger sales and mixes with the last-unit case were not tested.
- API log output was not captured.
- Tokens and passwords are not recorded in this file.
