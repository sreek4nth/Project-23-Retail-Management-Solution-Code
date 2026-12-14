# C1 Baseline Evidence: CompleteSale under concurrency (before fix)

Date: 2026-10-24
Source: branch phase-c1-transaction-core, HEAD 90bcda1, no code changed since the DEF-01 commit
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16 (native), API on http://localhost:5210
Database: boutiquepos_c1 (synthetic data only), tenant A (slug test-a)
Purpose: record current behaviour before atomic posting is implemented (VAL-CORE-01/03/04 baseline)

## Fixture

- Category "Test Category", product "Test Shirt" (GST 5%), variant TS-001-M (selling price 500)
- Stock entry of 100 units. Stock on hand before any sale: 100.

## Actions and results (direct observation)

1. One sale of 1 unit, cash 525: HTTP 200, INV-000001, subtotal 500.00, GST 25.00, total 525.00.
2. Ten identical sales (1 unit, cash 525) sent at the same moment using one HTTP client:
   - 7 returned 200 with invoice numbers INV-000002 to INV-000008, all different.
   - 3 returned HTTP 500.
   - The API exception text was not captured in this run.

## Database readback after step 2

| Check | Expected if every accepted sale were atomic | Observed |
|---|---|---|
| sales rows | 8 | 11 |
| invoices rows | 8 | 8 |
| sales_inventory_movements rows | 8 | 8 |
| sale_items rows | 8 | 11 |
| invoice_sequences.CurrentNumber | 8 | 8 |
| inventory_stocks.QuantityOnHand | 92 | 94 |

Sales with no invoice (found by LEFT JOIN on invoices.SaleId), all created 10:18:02:
- cd98e0a9-f66d-471e-84f0-353552151a6e
- 7fb1b727-68e5-4349-bb30-a5ffaa65a1f6
- e4ef1f73-d2ec-4b36-9702-c4f0c8177bde

## Findings

- F1 (direct, from rows): 3 partial postings exist. A sale and its line items were saved
  without an invoice or stock movement. Their requests returned HTTP 500.
- F2 (direct, from rows): stock on hand is 94, but 8 completed sales of 1 unit each should
  have left 92. Two stock decrements were lost.
- F3 (direct, from code, CompleteSale_Handler.cs): the sale, sale items, payment and payment
  splits are added to the shared context before InvoiceNumberGenerator is called (line 248).
  The generator calls SaveChangesAsync itself, so it commits them together with the
  sequence increment. The invoice, stock movements and stock update are saved later in
  the handler's own SaveChangesAsync (line 298).
- F4 (direct, from schema): a unique index on invoices (TenantId, InvoiceNumber) exists.
- F5 (inferred, not directly observed): the sequence read and increment has no lock, so
  concurrent requests can obtain the same number. The unique index would then reject the
  later invoice insert, which would explain the 3 errors and the orphaned sales. This needs
  the exception text to confirm.
- F6 (inferred): stock is read, changed and written without a concurrency check, which
  would explain F2.

## Not checked

- Exception text of the 3 failed requests.
- Payment and payment split rows for the 3 orphan sales (expected orphaned by F3).
- Whether any request changed stock without a movement row.
- Repeat runs. The race is timing dependent, so counts will differ between runs.

## After-fix criteria (to compare later)

- Every request returns 200 with a unique invoice number, or a defined rejection with no
  rows written.
- sales, invoices, sale_items, movements and payments all agree.
- Stock on hand equals 100 minus the units of accepted sales.
- The sequence has no gaps from aborted requests.