# C1 Evidence: Simultaneous First Sales For A New Tenant

Date: 2026-10-24
Branch: phase-c1-transaction-core (code commit 6cbe75b)
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16, database boutiquepos_c1, synthetic data only
Tenant: test-d (id 8296cea4-8436-4989-965b-31364d54f937), created by signup for this test

## 1. Purpose

Exercise the INSERT branch of the invoice-number upsert under contention: ten sales for a tenant with no invoice_sequences row, submitted at the same time.

## 2. Steps and observations

1. Signup created tenant test-d. Via the API: one category, one product (GST 5), one variant TD-001-M (cost 300, price 500) and a stock entry of 20 units.
2. Before the burst, invoice_sequences had 0 rows for this tenant (psql count = 0).
3. Ten cash sales of 1 unit each (grand total 525) were started back to back from one HttpClient with PostAsync and awaited together.
4. API results: 10 of 10 returned HTTP 200, with invoice numbers INV-000001 to INV-000010, no repeats and no errors.
5. Database readback (psql): sequence INV:10; invoices 10 total, 10 distinct; minimum INV-000001, maximum INV-000010; sales 10; stock on hand 10.

## 3. Result

Passed for the tested burst. Ten simultaneous first sales produced consecutive unique numbers with no failed request, and sales, invoices, sequence and stock agree (20 - 10 = 10).

## 4. Boundaries

- Single run. The requests were started back to back, but actual overlap inside the server was not measured.
- Payment, ledger and movement rows were not read back for this tenant in this run.
- API log output for the run was not captured.
- Tokens and passwords are not recorded in this file.
