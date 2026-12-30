# P5a: everyday pages (catalogue, stock, customers, suppliers, painters, returns, day close)

Base: P4 (branch p4-dashboard). Adapt: the design package's page style, rebuilt in our code. No code merged from it.

## What changed (28 pages)
Catalogue: Categories, Brands, Products, Product variants. Stock: Inventory overview, Stock entry, Adjustments,
Current stock, Stock ledger, Low stock, Damaged stock, Valuation, Stock by place, Minimum stock, Stock counts.
People: Customers, Customer detail, Suppliers, Supplier detail, Painters. Returns: overview, history, detail,
new return, exchange. Day close: My shift, DayBook, Daily reconciliation.

- Every page now has the same head: title, one help line, buttons on the right (no boxed header, no narrow
  centred page, no emoji in titles).
- Tables use the shared table style (same header colour, no capital-letter headers, numbers right-aligned).
- Error messages use the shared red note; main buttons use the shared primary button.
- The change was made with a small, conservative script (`legacy_ui.py`, kept outside the repo) that only rewrites
  style objects it fully understands, then checked by hand on screenshots. Customers, Painters and Return history
  had small hand edits (emoji removed, table class, "← Returns overview").

## Not changed
- No logic, data, wording of rules, permission or backend change. Forms, dialogs and modals keep their fields.
- Pages not in this list (reports, administration, settings, integrations, GST, documents) come in P5b.

## Tests
- New `src/pages/P5aPages.test.ts` (28 checks: each page has the shared head; no centred narrow page; no emoji).
- All earlier tests unchanged and passing. Full frontend run in the workspace: 116 files, 465 tests.

## Evidence (synthetic mock data, 1366 × 768)
- `P5a_before_sheet.png` and `P5a_after_sheet.png`: 12 pages side by side.
