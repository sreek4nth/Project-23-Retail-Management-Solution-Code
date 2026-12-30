# P2b: counter bill lines as a compact table

Base: P2 (branch p2-counter). Status: built and tested in the workspace; laptop and CI checks pending.

## What changed
- `BillingCartPanel` has a new `layout` prop: `'cards'` (default, the POS page, unchanged) or `'table'`.
- The full-screen counter uses `layout="table"`: one row per line with #, Item (name, SKU, size/colour), Unit,
  Qty, Price ₹ (the "Sell at" box), Discount, Amount ₹ (after line discount) and a remove button.
- The item search is now at the top of the right side (always in view); the bill summary and Pay sit under it in a compact box, so everything fits on a 1366 × 768 screen.
- The painter choice (optional, only when painters exist) moved from the customer box into the bill summary on the counter, so the customer search keeps its full width. The POS page is unchanged. Linking the painter after the bill is saved works as before.
- Notes that need room (price change needs manager approval, discount above 10 %, a wrong price, estimate lines)
  go in a thin row under the line.
- Idea taken from the design package's counter grid; written here in our own code (no code merged from it).

## Not changed
- The same handlers and rules as the card layout: quantity within stock, unit lines in whole units,
  price-override approval, rate choice, line discount, estimate lines fixed.
- No backend, calculation or authorization change.

## Tests
- New `BillingCartPanel.table.test.tsx` (4 tests) and one counter test for the painter place. Full frontend run in the workspace: 113 files, 431 tests.

## Evidence
- `P2b_counter.png` (1366 × 768, synthetic mock data). The unit column is empty there because the mock items have no units.
