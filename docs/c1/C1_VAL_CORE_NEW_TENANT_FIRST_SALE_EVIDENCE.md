# C1 Evidence: First Sale For A New Tenant

Date: 2026-10-24
Branch: phase-c1-transaction-core (code commit 6cbe75b)
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16, database boutiquepos_c1, synthetic data only
Tenant: test-c (id f2d89540-f52e-4524-96f8-348d700bb665), created by signup for this test

## 1. Purpose

Exercise the INSERT branch of the invoice-number upsert (a tenant with no invoice_sequences row) through the real API.

## 2. Steps and observations

1. Signup created tenant test-c.
2. Via the API: one category, one product (GST 5), one variant TC-001-M (cost 300, price 500) and a stock entry of 5 units.
3. Before the sale, invoice_sequences had 0 rows for this tenant (psql count = 0).
4. One cash sale of 1 unit via POST /api/sales.
5. API response: invoice INV-000001, subtotal 500.00, GST 25.00, grand total 525.00, payment Cash 525.
6. Database readback for the tenant (psql): sequence INV:1; invoices 1 (INV-000001); sales 1; stock on hand 4.

## 3. Result

Passed for this scenario. Numbering for a new tenant started at INV-000001 independently of the other test tenant (which was at 21), and sale, invoice, sequence and stock agree.

## 4. Boundaries

- One sequential first sale. Two simultaneous first sales for the same new tenant were not tested.
- Payment, ledger and movement rows were not read back for this tenant in this run.
- Tokens and passwords are not recorded in this file.
