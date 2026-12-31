# P5d: counter screen as in the design package's counter

Base: P5c (main `8af0e45`). Adapt: Aliya's counter screen (her "Find an item" window and bill table), rebuilt in our
code. No code merged from her package. Requested by the developer on 31 Dec 2026 with her two counter screenshots.

## What changed
- Top bar: a green dot and "Bills are recorded for <shop code> – <shop name> · <legal entity>" (amber dot and
  "All shops: choose a shop before billing" when no shop is chosen); the cashier's name on the right; Leave counter.
- **Find an item** is now a window over the bill (F2), as in the package: type a name or code, Up / Down, Enter adds
  the item and returns to the scan box; Esc or a click outside goes back. The side column no longer holds the search.
  An unknown scan still puts its code in the search without moving the focus out of the scan box (Set 02 09).
- Bill table: # · Item (name in bold, SKU) · **Stock** · Qty · Unit · Price ₹ · Discount · **GST** · Amount ₹ · ×.
  The line being edited is marked with a left bar. The table's own subtotal line was removed (it is "Before
  discount" in the summary).
- Bill summary fills the right column: Items, Before discount, Discount, Taxable value, GST, Painter, **Bill discount**
  (label on the counter only; the POS page keeps "Invoice Discount"); **To pay** and **Pay** at its foot.
- Key bar on one line at 1366 px.
- Round 2 (developer review on the laptop, same day): the shift line ("Bills are recorded for <shop> · Counter
  <counter>") moved from a box under the scan row into the top bar; **Find a customer** is a window too (F10 or a click
  on the customer box), the box shows the chosen customer with a remove button, and Sell on credit (owner / manager,
  chosen customer) sits in the bill summary; the rate choice moved into the thin row under its line, so each line is
  one row; the unit box is narrower; the scanner help line is hidden on the counter (kept on the POS page); "Add at
  least one item" is no longer shown on an empty bill (the empty table says it).

## Not changed
- Keys stay as before (F2 find, F8 payment, F9 complete, F10 customer, F3 previous bills …); the package's own key
  layout (F8 change line, Shift+F3 new customer, Shift+F2 estimates) was not taken: those are new functions.
- Same state, handlers, checks, totals and server calls. No backend change.

## Tests
- Counter test added (F2 opens Find an item, Esc returns to the scan box, Stock and GST columns, F10 opens Find a customer and Esc closes it).
- Table test updated (no subtotal line in the table layout).
- Full frontend run in the workspace: 118 files, 513 tests.

## Evidence
- `P5d_counter.png`, `P5d_find.png`, `P5d_customer.png` (synthetic, 1366 × 768).
