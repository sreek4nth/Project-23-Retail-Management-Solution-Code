# C1 Evidence: Last-unit race (VAL-CORE-04, partial)

Date: 2026-10-24
Source: branch phase-c1-transaction-core, commit 6cbe75b (atomic CompleteSale posting), docs commit 706af58
Environment: Windows 11, .NET 8.0.426, PostgreSQL 16 (native), API on http://localhost:5210
Database: boutiquepos_c1 (synthetic data only), tenant A (slug test-a)
Connection: environment variable ConnectionStrings__DefaultConnection. No config file changed.

## Fixture

- Variant TS-001-L (id 467acdf9-4a67-4e81-8584-c6e50bb7e6f4), selling price 500, GST 5%.
- Stock set to exactly 1 unit through POST /api/stock-entries (response: quantity 1, updatedQuantityOnHand 1).
- State before the race (from the earlier readback): 22 sales, 19 invoices, invoice sequence 19.

## Action

5 simultaneous POST /api/sales requests, each for 1 unit of TS-001-L, cash 525, sent from one HTTP client
so that they overlap in time.

## Result (direct observation)

- 1 request returned HTTP 200 with invoice INV-000020.
- 4 requests returned HTTP 400: {"error":"Insufficient stock for Test Shirt (TS-001-L): requested 1."}
- No HTTP 500.

## Database readback after the race

| Check | Expected | Observed |
|---|---|---|
| sales | 23 | 23 |
| invoices | 20 | 20 |
| sale_items | 23 | 23 |
| payments | 23 | 23 |
| sales_inventory_movements | 20 | 20 |
| invoice_sequences.CurrentNumber | 20 | 20 |
| stock on hand, TS-001-L | 0 | 0 |
| stock on hand, TS-001-M | 183 | 183 |
| sales without an invoice | 3 | 3 |

The 3 sales without an invoice are the orphans from the baseline run (C1_VAL_CORE_BASELINE_EVIDENCE.md).
They were kept as evidence. No new orphan appeared.

## Reading

- Exactly one sale was posted for one unit. Stock never went negative.
- The rejected requests wrote no sale, invoice, item, payment or movement rows.
- INV-000020 follows INV-000019, so the allocation left no gap.
- The rejection text does not contain "only N available". That is the wording of the atomic stock UPDATE in
  CompleteSale_Handler.cs, not of the early pre-check. This suggests the 4 rejected requests passed the stale
  pre-check and were stopped by the database guard. This is inferred from the text, not proven from a trace.

## Limits

- One run of 5 requests, one tenant, one variant, one line per sale. The race is timing dependent.
- Not covered here: duplicate variant lines in one sale (SaleCalculator.ToDictionary throws on a repeated
  variant id), sales with several variants (deadlock ordering), failure injection (VAL-CORE-01),
  response loss and replay (VAL-CORE-02), the unit and stock semantics for decimal quantities (Task 6).
- Rejected requests currently return HTTP 400 with a free-text message. A stable error contract is not defined yet.