# C1 Evidence: Failure injection during CompleteSale (VAL-CORE-01, partial)

Date: 2026-10-24
Source: branch phase-c1-transaction-core, commit 6cbe75b (atomic CompleteSale posting)
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16 (native), API on http://localhost:5210
Database: boutiquepos_c1 (synthetic data only), tenant A (slug test-a)
Connection: environment variable ConnectionStrings__DefaultConnection. No config file changed.

## Method

A temporary PostgreSQL trigger was created on boutiquepos_c1. No application code was changed.

- Function c1_test_fail() raises the exception "C1 failure injection" when the inserted row's
  ProductVariantId equals the test variant TS-001-S (id 6aa23af0-a99f-4080-b658-9e75030d411e).
- Trigger c1_test_fail_trg: BEFORE INSERT ON sales_inventory_movements, FOR EACH ROW.
- Trigger count in the database before creating it: 0. After removing it: 0.

Failure point: the stock-movement insert in the final SaveChanges. At that point the invoice number has been
allocated, the stock has been deducted by the atomic UPDATE, and the sale, items, payment and invoice are staged.

## Fixture

- Variant TS-001-S, stock set to 10 through POST /api/stock-entries (response updatedQuantityOnHand 10).

## Results (direct observation)

Before snapshot (psql):

| sales | invoices | sale_items | payments | movements | sequence | stock_S |
|---|---|---|---|---|---|---|
| 23 | 20 | 23 | 23 | 20 | 20 | 10 |

Action: one POST /api/sales for 1 unit of TS-001-S (cash 525). Result: HTTP 500.

After snapshot (psql):

| sales | invoices | sale_items | payments | movements | sequence | stock_S |
|---|---|---|---|---|---|---|
| 23 | 20 | 23 | 23 | 20 | 20 | 10 |

The after snapshot is identical to the before snapshot. The invoice number allocation, the stock deduction and
every staged row were rolled back.

Follow-up after dropping the trigger and function: one POST /api/sales for 1 unit of TS-001-S returned
HTTP 200, invoice INV-000021, grand total 525.00. INV-000021 follows INV-000020 with no gap.

## Comparison with the baseline

Before the fix (C1_VAL_CORE_BASELINE_EVIDENCE.md), a failure after the number allocation left committed orphan
sales, items and payments (3 sales without an invoice) because the number generator committed the staged sale rows
early. After the fix, the same class of failure leaves no rows and consumes no number.

## Limits

- One failure point only. Not covered: failure before number allocation, after the invoice insert, at the final
  commit, in the audit write (the sale path has none), or a crash of the whole process.
- Response loss after a successful commit is not covered. The client cannot tell that the sale succeeded and may
  retry and double-post until idempotency (Task 4) exists.
- The API log text for the 500 was not captured, so the cause is inferred from the armed trigger.
- The 500 response body was reported as empty in this run. That was a test-method limit, not a finding; see the correction at the end of this file.
- One run. The check is deterministic for this failure point but covers a single sale on a single variant.

## Correction (2026-10-26)

The statement that the 500 response body was empty came from a test that did not read the response stream (Windows PowerShell 5.1 leaves ErrorDetails empty). The API has a global exception handler in Program.cs that returns JSON for unhandled exceptions: {"error": "An unexpected error occurred. Please try again or contact support."}. On 2026-10-26 this body was read from the response stream for a different failing request (duplicate variant lines; see C1_VAL_CORE_DUPLICATE_LINE_EVIDENCE.md); it was not re-read for the forced-failure run in this file. The remark that no error contract exists was also too strong: validation errors (400), not-found errors (404) and unexpected errors (500) all return JSON with an error field. Sale failure messages remain free text without error codes. The rollback results in this file are not affected.
