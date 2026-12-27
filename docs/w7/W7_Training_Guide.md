# W7 training guide (on the deployed screens)

NR-25 (training), UX-08. Train on the **release commit** that will run in the shop, on a synthetic copy, never on
customer data before the Go decision. Menu names below are the ones on screen. Each session ends with the person
doing the task alone; tick the sign-off at the end.

## 1. Cashier (about 45 minutes)

| Task | Where / keys | Practise until |
|---|---|---|
| Sign in with your own login and Store ID | Login page | no help needed |
| Open your shift (shop, counter, opening cash) | Billing → My Shift | shift shows open |
| Bill by scanning | Billing → Counter (full screen); **F4** scan box | 3 items, one scanned twice |
| Find an item without a label | **F2** item search; arrows + Enter | out-of-stock items are skipped |
| Customer (optional) | **F10** | walk-in and a saved customer |
| Pay: cash, UPI, card, split | **F8** tender | change shown correctly |
| Complete the bill once | **F9** | one bill, receipt prints |
| Hold and recall a bill | **F6** / **F7** | recalled bill unchanged |
| Previous bills and a numbered reprint | **F3** | copy 2 printed |
| Help on the counter keys | **F1** | — |
| "Result not recorded" | Do not retype; tell the manager (Admin centre check) | understands why |
| Return or exchange (if allowed for your role) | Returns → Process Return / Exchange | one return on a test bill |
| Close your shift and count cash | Billing → My Shift → Close | variance explained |

Not for cashiers (the server refuses): reports of all shops, staff, backup, settings.

## 2. Manager (about 60 minutes, after the cashier session)

| Task | Where |
|---|---|
| Shop switcher: only your shops | top bar |
| Products, categories, brands, units; price and rates | Product Master |
| Stock entry with a reason; adjustment; stock count; transfer; minimum stock | Inventory |
| Stock by place (shop and godown) | Inventory → Stock by place |
| Purchase order → goods receipt; direct purchase; supplier documents | Purchasing |
| Supplier bills and payments | Suppliers |
| Customer dues and collections | Customers |
| Estimates and converting to a bill | Billing → Estimates |
| Deliveries | Inventory → Deliveries |
| DayBook close; exceptions | Reconciliation → DayBook, Exceptions |
| Business reports for your shops | Reconciliation → Business Reports |
| Admin centre: find a record by ID, needs attention, This build | Administration → Admin centre |
| Scanners & printers, Test print, Scanner test | Administration; Settings |

## 3. Owner / administrator (about 60 minutes)

| Task | Where |
|---|---|
| Overview dashboard and backup warning | Dashboard → Overview |
| Shops, legal entities (GSTIN), counters, godowns | Administration → Shops & Counters |
| Staff: give / remove shop access; **switch a login off / on; change manager ↔ cashier** (with a reason) | Administration → Staff Access → Staff logins |
| Support access (time-limited, audited) | Administration → Support Access |
| Backup: record each backup, restore test, diagnostics file | Administration → Backup & Diagnostics |
| Opening data import (cutover only) | Administration → Opening Data Import |
| Audit log | Administration → Audit Log |
| All reports: sales, tax / HSN, margin, balances, payables, valuation; Daily Reconciliation | Reports; Reconciliation |
| Settings (each change is versioned): receipt footer, print format and width, UPI ID, backup frequency | Settings |
| GST settings and HSN codes | GST & Tax |
| Incident triage, backup / restore, device swap, safe retry | `W7_Support_Playbook.md` section 4 (rehearse 4.1, 4.2, 4.3, 4.6) |

## 4. Sign-off

| Name | Role | Date | Trainer | Tasks done alone (yes / list) | Signature |
|---|---|---|---|---|---|
| | | | | | |
