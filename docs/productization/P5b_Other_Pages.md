# P5b: reports, purchase details, administration, settings, GST, integrations, devices

Base: P5a (branch p5a-pages). Adapt: the design package's page style, rebuilt in our code. No code merged from it.

## What changed (44 pages)
Reports (business reports, sales, products, customers, margin, stock levels, stock movement, valuation, customer
balances, supplier payables, tax/HSN); purchase order form/detail, goods receipt form/detail, reconciliation,
supplier bill posting and costing, supplier document (one bill), reading templates; catalogue import, units;
administration (admin centre, backup, support access, audit log, operations, exceptions, bulk jobs); settings
(extraction provider), GST settings, HSN codes; integrations (settings, provider, orders, order detail, sync logs,
notifications, product mapping); devices and scanner test; estimates list and editor; deliveries.

- The same page head as P5a (title, help line, buttons right), shared tables, red/green notes and primary buttons.
- Decorative emoji removed from titles, buttons and notes (🧾 ✅ ⚠️ and the integration icons, now two-letter tiles).
  Customer balances "Over limit" now says "Yes" without the emoji.
- Conditional colours and highlights (e.g. disputed or mismatched rows, below-zero quantities) are kept.

## Not changed
- No logic, data, permission or backend change.
- Printed documents stay exactly as they were: A4 invoice and estimate, GST invoice page, test print. The login page too.

## P5a correction in the same round
- The P5a conversion had dropped three conditional colours (low stock at zero, shift variance, disputed supplier
  bill row). The conversion script was fixed and P5a was rebuilt; the P5a zip was re-sent before it was applied.

## Tests
- New `src/pages/P5bPages.test.ts` (44 checks). Full frontend run in the workspace: 117 files, 509 tests.

## Evidence (synthetic mock data)
- `P5b_after_sheet.png`. Some pages show blank with the screenshot mock (its answers do not have every field);
  those pages are covered by their own tests, which pass.
