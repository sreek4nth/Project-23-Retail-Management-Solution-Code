# Release notes: W7 release candidate

| | |
|---|---|
| Release candidate | the merge commit of W7-0, recorded with its CI run in the review repository (`w7/`). The commit that runs in the shop must equal it (Admin centre → This build; smoke check `build`) |
| Previous tested revision | `450bc55195be4c93bd8bb36383100daf04e11636` (W6 final, CI #264) |
| Database migrations | 81 (unchanged since W6-0a) |
| Status | **Candidate for rehearsal and customer acceptance. Not released to a customer.** Customer cutover is not authorized |

## What the system does (by area)

- **Counter billing:** full-screen counter with function keys (F1-F10), scanner profiles and test page, queued
  scans, item search, split tenders (cash / UPI / card recorded, no bank confirmation), hold / recall, one bill per
  key press (exactly once, with recovery by operation ID), numbered reprints, thermal and A4 documents.
- **Shops and staff:** several shops, counters and godowns under legal entities; each shop's invoices carry its own
  entity name and GSTIN; per-shop staff access; owner switches staff logins off / on and changes manager ↔ cashier
  (audited; takes effect at the next click).
- **Stock:** stock by shop and godown, entries (keyed), adjustments, counts with approval, transfers, minimums,
  damaged stock, deliveries between shops, valuation.
- **Purchasing:** purchase orders, goods receipts to a chosen place, direct purchases, supplier bills with cost
  parts, supplier payments and allocations, supplier document review workspace with local OCR (external AI off).
- **Customers:** credit sales with limits, dues and collections, returns and exchanges on credit bills (dues lowered
  first), estimates and conversion.
- **Shifts and money:** shifts per counter, cash movements, denomination count, close with variance approval,
  DayBook, daily reconciliation, exceptions, painters' commission (recorded payouts only).
- **Reports:** business reports by shop / entity / group, the older reports limited to users who see every shop,
  tax / HSN, margin (cost visible only when allowed), balances and payables.
- **Administration:** admin centre (find a record by ID, needs attention, posting and counter times, this build),
  versioned settings, device profiles, support access, audit log, backup records and restore tests, redacted
  diagnostics, import / export jobs, opening data import (customers, suppliers, dues, opening stock).
- **Operations:** container image tagged with the exact commit, backup / restore / scheduled-backup scripts for the
  shop computer, first-day smoke script, cutover and rollback runbooks.

## Changed in this candidate (W7-0)

- The running server reports its source revision to signed-in users (`GET /api/system/build`, Admin centre →
  This build); the container image carries the commit as a label and in the server assembly (CI checks both).
- First-day smoke script (`scripts/cutover/first-day-smoke.mjs`), read-only.
- W7 documents in `docs/w7/`. No change to business rules, data or screens other than the This build panel.

## Known limitations (accepted only when signed; gap register and release gates)

| Area | Limitation | Gate / record |
|---|---|---|
| Acceptance | AT-01..AT-10 not run with the customer (component evidence only) | G-01 |
| Performance | Measured on the developer laptop only; billing during a large import not measured; no approved targets; large imports outside billing hours | G-10, GAP-W6-005 |
| Hardware | Actual printer and scanner not tested | G-08, G-09 |
| Statutory | e-invoice / e-way bill not built; applicability not decided | G-11, DEC-11 |
| Multi-entity | One invoice series for the business; cross-entity billing refused | GAP-W6-004, DEC-01e |
| Payments | UPI / card recorded only; no bank confirmation; merchant QR details pending | G-12 |
| Backup | Local scripts and records; no production backup service, policy or off-site copy decided | G-06, DEC-10d |
| Migration | Real Xenia export not received; opening balances not approved | G-05, DEC-10c |
| Security | Privileged MFA not verified | G-14 |
| Hosting | Cloud qualification blocked (no approved environment or cost) | NR-22 |
| Screens | Some refused screens still open by address (server refuses the data); mixed refusal codes | GAP-W6-007 |

## Not included

Unapproved cutover, payment confirmation, offline billing, WhatsApp API, paid / external AI, automated payouts,
autonomous financial posting, cloud spend.
