# C1 Evidence: Duplicate Variant Lines In One Sale (open defect)

Date: 2026-10-26
Branch: phase-c1-transaction-core (code commit 6cbe75b)
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16, database boutiquepos_c1, synthetic data only
Tenant: test-d (id 8296cea4-8436-4989-965b-31364d54f937)

## 1. Purpose

Record what happens when one sale request lists the same ProductVariantId twice.

## 2. Method

One cash sale (grand total 1050) was sent with two item lines for variant TD-001-M, 1 unit each. Counts, the sequence and the stock were read with psql before and after.

## 3. Observation

- The API returned HTTP 500. The response body, read from the response stream, was JSON: {"error":"An unexpected error occurred. Please try again or contact support."}
- Every count, the sequence (33) and the stock (M 27, L 20) were identical before and after: sales 58, sale_items 78, payments 58, payment_splits 58, invoices 55, movements 75, ledger 83.

## 4. Assessment

- No partial or duplicated financial document was created, so the integrity goal holds for this input.
- The API log shows System.ArgumentException: An item with the same key has already been added, with the duplicated variant id as the key. This confirms that a dictionary keyed by variant fails on a repeated line. The client only sees the generic 500 message and cannot tell that duplicate lines were the cause.
- This is an open defect: a cashier who scans the same item twice gets a server error.

## 5. Decision needed

The reviewer must choose the policy: reject duplicate lines with a clear 400 message, or merge them into one line with the summed quantity. No code has been changed for this yet.

## 6. Boundaries

- Single run with two identical lines of quantity 1. Other quantities and three or more duplicates were not tried.
- Tokens and passwords are not recorded in this file.

## 7. Correction (2026-10-26)

The first version of this file said the 500 response body was empty. That came from a test that did not read the response stream (Windows PowerShell 5.1 leaves ErrorDetails empty). Reading the stream showed the generic JSON error body quoted above, and the API log confirmed the cause. The integrity result (no partial document, all counts, sequence and stock unchanged) is not affected.
