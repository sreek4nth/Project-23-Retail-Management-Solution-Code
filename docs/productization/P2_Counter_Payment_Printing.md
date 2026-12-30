# P2 - counter, payment window, UPI QR, receipt bar (productization)

Decision of the joint walkthrough (29 Dec 2026): **Adapt** - the layout of Aliya's design package (`counter*.png`,
`counter_payment.png`), rebuilt on this project's billing page. Her `CounterView` / `TenderWindow` were marked "read,
not copy" and were not copied: this project's counter has more behaviour (units, pack barcodes, credit, held bills,
estimates, uncertain-sale recovery), which all stays as it is.

| Screen | What changed (look and arrangement only) |
|---|---|
| Counter (full screen) | dark top bar (Counter, shop, cashier, Leave counter); scan and customer in one band, with notices under them; bill lines left; **Bill summary** right (items, discount, taxable value, GST, invoice discount) with **To pay** large and a **Pay** button; the item search stays in view under the summary; the key bar is now **buttons** (each runs the same action as its key; unusable ones are disabled) |
| Payment window | window look; **To pay** and **Change to give / Still due / On credit** large at the top; quick keys Alt+1/2/3 as buttons; Complete sale shows its key |
| UPI | the shop's QR picture larger (200 px) beside **"₹ amount by UPI"** and the UPI ID; still only a manual check (no bank confirmation) |
| POS billing (in the menu) | page title and help line, panels: customer, scan, then item search left and the bill right (sticky), To pay box, Hold / Complete as large buttons |
| Receipt print page | the screen-only bar in the dark style (status, reason, Print, Close, paper); the receipt sheet is shown centred on a grey page. **The printed receipt is unchanged.** |

Not changed: keys and their defaults, every check and server call, calculations, units, credit rules, printed sheets.
Tests: all existing billing / counter / receipt tests unchanged and passing; `P2Counter.test.tsx` (3): key-bar buttons
run the actions, the payment window shows To pay and the change, the UPI box shows the amount, ID and QR.

Open for P2b: the bill lines as a compact table (her `CounterGrid` idea) - the lines still use the card layout of
`BillingCartPanel`, which takes more height; measurement of keys / seconds with Aliya (Timing tab).
