# P3: purchase screens

Base: P2b (branch p2b-lines). Adapt: the design package's purchase layouts, rebuilt in our code. No code merged from it.

## What changed
| Screen | Change |
|---|---|
| Purchase orders | Page head with **Supplier documents**, **+ Direct purchase** and **+ New Purchase Order**; filters with labels; one table. The PO number is a link (opens from the keyboard too). |
| Direct purchase | Three boxes: **Supplier bill**, **Items** (a table with an empty-state line, item search in the box head), **Bill amounts**. Totals and **Post purchase** in a foot bar that stays in view. A note says a bill for a purchase order is posted from that order's goods receipt (otherwise stock is added twice). |
| Supplier documents | Page head with the templates link, the same note, an upload box, status counts as toggle buttons, one table; status as a coloured badge; "How read" in plain words (PDF text, Photo (OCR), Typed by hand). |
| Supplier document (one bill) | When approved, a warning next to **Post purchase**: it makes a new direct purchase; a PO bill goes through the goods receipt. |
| Receive goods (GRN) | Column names above the line boxes (Item, Received now, Free, Cost per unit, Quality remarks); each box has a screen-reader name. |

## Not changed
- Same fields, checks, totals and posting as before. No backend, calculation or authorization change.
- The package's extra direct-purchase fields (received date, tax on freight, printed total, due date, cash discount) were **not** added: that would be new business scope.
- PO form, PO detail, reconciliation and supplier bill pages already use the P1 styles; they are left for P5.

## Tests
- New `src/pages/purchasing/P3Purchases.test.tsx` (3 tests). All earlier purchase tests unchanged and passing.
- Full frontend run in the workspace: 114 files, 434 tests.

## Evidence (synthetic mock data, 1366 × 768)
- `P3_before_*.png` and `P3_after_*.png`: purchase orders, direct purchase, supplier documents, receive goods.
