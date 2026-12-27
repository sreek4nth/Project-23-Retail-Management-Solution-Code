# W6-4 Customer acceptance rehearsal and role journeys (synthetic)

Scope: W6-03 (AT rows as component evidence), W6-04 (role journeys), NR-25, UX-07.
Data: synthetic only (`c4-walkthrough` store and W6-3 `SYNV-` items). No customer data.

## 1. Status rules

| Result | Meaning |
|---|---|
| PASS | The step was run and the expected result was seen and recorded. |
| PARTIAL | Run, but part of the expected result was not seen or not checked. |
| BLOCKED | Cannot run: a named dependency is missing (samples, device, decision). |
| NOT_RUN | Not run yet. |
| NOT_VERIFIED | Run, but the result cannot be confirmed from what was recorded. |

- A synthetic rehearsal is **component evidence**. It never closes an AT row.
- An AT row is accepted only after the integrated run with approved owner/accountant samples, a witness and signed disposition (Set 04, 06_Customer_Acceptance). Until then the AT acceptance column stays `NOT_RUN`.
- A failed or unavailable check stays open. Do not write PASS for something not seen.

## 2. Automated component evidence (every CI run)

The CI backend job runs `scripts/acceptance/at-component-report.py` on the exact test results of that commit. It writes `at-component.md` into the `backend-evidence-<sha>` artifact and into the run summary.

- The mapping of AT rows to test classes is in `scripts/acceptance/at-map.json`, with the items no automated test covers.
- The step fails if a mapped test fails or a mapped class has no tests (the map is out of date).
- To run it on the laptop after `dotnet test --logger trx`:
  `python scripts/acceptance/at-component-report.py scripts/acceptance/at-map.json <path>\*.trx`
  (on the laptop, the CI-only tests show as "Not run", so rows show `COMPONENT_PARTIAL`; that is expected.)

## 3. AT rehearsal sheet (manual, synthetic)

Logins: `owner@`, `manager@`, `cashier@c4walkthrough.test`, Store ID `c4-walkthrough`, manager PIN from the demo setup. Type passwords yourself; never show them on screen or in a recording.

For each row, record: date, commit SHA, user, result, evidence (screenshot or file name), notes.

| AT | Synthetic steps | Expected | Cannot be shown with synthetic data |
|---|---|---|---|
| AT-01 | Owner: switch shop A / B. Manager of shop A: open shop B's bill, shift and stock by URL. Bill in shop A, deliver from shop B (`/deliveries`). | Shop switch works. Shop B data refused by the server (403/404). Delivery moves stock once, no second sale. Bill shows its own entity name and GSTIN. | Cross-entity B2B (DEC-01). Approved sample. |
| AT-02 | Search an item by words (no code). Bill one line in a second unit (box/piece). Pick rate 2 of 5. Open customer price history. Copy an estimate twice and change one copy. | Item found by words. Base quantity correct. Chosen rate saved on the line. History shows the old rate and bill. Original estimate unchanged. | Customer's mandatory classification rule. Approved items and rates. |
| AT-03 | Convert selected estimate lines. Pay cash + UPI + card in one bill; make a credit bill. Return one line and refund. Press Pay twice quickly / retry after a network stop. | One invoice; tenders recorded separately; return refunds only what was paid; no second bill or refund from the retry. | Real UPI/card confirmation (out of scope). |
| AT-04 | Purchase with one free item, cash discount, freight and tax. Receive goods, post the bill, return one item. | Payable, stock and item cost add up in the supplier payables and valuation reports. | Approved supplier bills and costing rule set. |
| AT-05 | Upload a synthetic supplier PDF/image. Correct an unmatched line in review. Upload the same file again; upload an unreadable file. Approve and post. | Draft created; correction kept; duplicate returns the first document; unreadable refused; posts once. | Agreed real supplier documents. External AI stays off. |
| AT-06 | Stock by place, stock count with approval by a second person, mark damaged, minimum stock list, transfer shop to godown. | Counts apply once after approval; damaged leaves sellable stock; low items listed; places add up to the total. | Customer shortage policy. |
| AT-07 | Opening dues (W6-1a import of a small fake file), credit sale, part payment against chosen dues, reverse a payment, record an expense, close the day in DayBook. | Dues and payments add up per entity; reversal reopens the due once; DayBook cash matches the counted cash. | Approved Xenia opening balances (DEC-10). |
| AT-08 | Painter on a bill, return part of it, record a manual payout. Business report filters by shop/date. Print invoice and estimate preview; share the PDF by hand. | Commission follows the return; paid once; filters change totals; preview prints. | Real printer paper/alignment (GAP-W5.1-001, GAP-W5-003). Customer phone sharing demo. |
| AT-09 | Cashier opens manager/owner pages and APIs by URL. Run a catalog export while billing. W6-2 backup and isolated restore count check. Stop the API during a bill, start it, retry. | Refused by the server. Billing continues during export. Restore counts match. Retry gives the first result, no double post. | Real Xenia migration (DEC-10). Approved performance targets. |
| AT-10 | — | — | BLOCKED: needs the customer representative, actual hardware, defect disposition and signed readiness. |

## 4. Role journeys (W6-04, UX-07)

Do each journey with the keyboard only once, and once at a narrow window (about 1024 px wide, then about 768 px). Record anything that cannot be reached or is cut off.

| Role | Must complete | Must be refused (check by URL too, not only the hidden menu) |
|---|---|---|
| Owner | Dashboard and backup warning; organization and entity GSTIN; staff access; opening import; business reports; backup diagnostics; DayBook close. | — |
| Manager (all shops) | Counter bill; estimate to bill; return; purchase and goods receipt; stock count approval; supplier payment; DayBook. | Owner-only: staff access, support access, backup, opening import, inventory ledger, valuation. |
| Manager limited to shop A | Same as manager, in shop A only. | Any shop B bill, shift, stock, collection or report (server 403/404, nothing saved). |
| Cashier | Open shift; scan and bill; cash/UPI/card/credit tender; reprint; close shift with note count. | Manager functions: HSN create/map, supplier pages and APIs, price override without PIN, stock adjustment, reports. |
| Switched-off user | — | Owner: Staff Access → Staff logins → Switch off (with a reason). The open session's next request is refused; Switch on does not revive it; a new sign-in works (W6-C06). |

The cashier can open the `/suppliers` page but the server refuses its data (tidy-up noted in W6-0b); record it as seen.

## 5. Not claimed

- No physical printer or scanner result is claimed from keyboard simulation or print preview.
- No performance target is claimed as approved (see Performance_W6-3.md).
- A local backup rehearsal is not a production backup service.
- No GST/e-invoice/e-way bill applicability is decided here; that is for the owner and the accountant (W6-05).
