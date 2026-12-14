# C1 Evidence: Forced Failure At Two Further Points (VAL-CORE-01 partial)

Date: 2026-10-24 (final follow-up sale run on 2026-10-26)
Branch: phase-c1-transaction-core (code commit 6cbe75b)
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16, database boutiquepos_c1, synthetic data only
Tenant: test-d (id 8296cea4-8436-4989-965b-31364d54f937)

## 1. Purpose

Show that a failure after the sequence increment and the stock deduction leaves no partial document, at two further points than the earlier evidence in C1_VAL_CORE_01_FAILURE_INJECTION_EVIDENCE.md.

## 2. Method

A temporary PostgreSQL trigger was created, one cash sale of 1 unit (grand total 525) was sent through the API, and then the trigger and its helper function were dropped. Row counts, the tenant sequence and the tenant stock were read with psql before and after.

- Injection 1: BEFORE INSERT trigger on payments raising an exception (failure in the middle of the save).
- Injection 2: deferred constraint trigger AFTER INSERT on payments raising an exception, so the failure happens at COMMIT after every insert succeeded.

## 3. Baseline before each injection

| Item | Injection 1 | Injection 2 |
|---|---|---|
| Tenant sequence | 10 | 12 |
| Tenant stock | 10 | 8 |
| sales, sale_items, payments, payment_splits (each) | 35 | 37 |
| invoices, sales_inventory_movements (each) | 32 | 34 |
| inventory_ledger | 38 | 40 |

## 4. Results

- Injection 1: HTTP 500. Every count, the sequence and the stock were identical to baseline. The next normal sale returned INV-000011 (no gap).
- Injection 2: HTTP 500. Every count, the sequence and the stock were identical to baseline. The next normal sale returned INV-000013 (no gap); sequence 13, stock 7, sales 38, invoices 35, ledger 41.

**Result:** Passed for both injection points.

## 5. Discarded runs

- Injection 1, first attempt: the client reported HTTP 0 because the API process was not running, so the request never reached the server. The run proves nothing and was repeated with the API running.
- Injection 2, first attempt: the helper function did not exist, so no trigger was created and the sale succeeded normally (INV-000012). It is an ordinary valid sale and is part of the second baseline. The run was repeated with the function and trigger created together.

## 6. Boundaries

- One run per injection point. The response body and the API log text for the failures were not captured.
- Failures were injected on the payments table only; the earlier evidence covered the stock-movement insert. The stock UPDATE statement and the sequence upsert were not targeted.
- Failure injection under concurrency was not tested.
- The triggers would affect every tenant while installed; they were used briefly on a local synthetic database.
- Tokens and passwords are not recorded in this file.
