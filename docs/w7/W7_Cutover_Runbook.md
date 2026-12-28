# W7 cutover runbook (first trading day)

**Status: PREPARED, NOT AUTHORIZED.** This is the procedure for the real cutover. It may be run on customer data only
after the written Go decision in section 1. Until then it is rehearsed on synthetic copies only
(`W7_Cutover_Rehearsal.md`). Requirement NR-25; check W7-01.

Words used: **release commit** = the exact tested Git commit chosen for the shop (CI green on that commit);
**cutover database** = the shop's new database; **legacy system** = Xenia.

## 1. Go / No-Go (all must be YES, in writing)

| # | Condition | Who approves | Evidence |
|---|---|---|---|
| 1 | Release commit chosen; CI green on it; Repomix SHA-256 recorded | Product Lead | CI run link |
| 2 | Retained limitations accepted (gap register, release gates G-04) | Customer, Product Owner | signed list |
| 3 | Xenia export received; opening files built; preview totals checked | Customer, accountant | preview receipts (DEC-10c) |
| 4 | Opening balances and stock value approved | Nandu's CA | signed totals |
| 5 | GSTIN per entity, invoice series and statutory documents decided | Customer, CA | DEC-01e, DEC-11 |
| 6 | Shop computer, printer and scanner tested on site | Product Lead with Sahir | device test records (G-08, G-09) |
| 7 | Backup policy decided: where the second copy goes, how often, who tests a restore | Customer | DEC-10d (G-06) |
| 8 | Staff list and roles; who switches staff off | Customer | DEC-12 |
| 9 | Support owner, contacts and warranty start date agreed | Product Lead, customer | `W7_Support_Playbook.md` section 1 |
| 10 | Rollback decision owner named (one person) and reachable on the day | Customer | name in section 7 |

Any NO = No-Go. Do not start section 2.

## 2. Freeze (no competing writers)

1. Agree the **freeze time** with the owner (after the last bill of the day in Xenia).
2. Xenia: stop billing, purchases, receipts and stock entries. Take the final Xenia export and its own backup.
   Write the freeze time and the last Xenia bill number on the cutover sheet.
3. New system: only **one** server process may run against the cutover database.
   `Get-Process BoutiquePOS.API` must show at most one process. No other laptop or test server points at it.
4. No staff sign-in until section 6 is done (only the person doing the cutover).

## 3. Final openings

1. Build the opening files from the final export (columns in `Opening Data Import` on screen; examples in
   `rehearsal-fixtures/`).
2. Import in this order: customers → suppliers → customer dues → supplier dues → opening stock. Preview each file
   first; import only when the preview shows no Invalid or Conflict rows, or the remaining ones are understood.
3. Reconcile (write the numbers on the sheet; all must match the approved totals):

| Item | Approved total | Preview total | After import (screen) | Match |
|---|---|---|---|---|
| Customer dues | | | Reports → Customer Balances | |
| Supplier dues | | | Reports → Supplier Payables | |
| Opening stock quantity / value | | | Inventory → Valuation; Stock by place | |
| Number of customers / suppliers | | | Customers / Suppliers lists | |

4. A second import of the same file must show **Already imported** for every row (nothing doubled).
5. Opening supplier dues are payables only: Business Reports purchases must not rise because of them.

## 4. Backup and restore readiness

1. Take a backup of the cutover database **after** the openings (`Backup-BoutiquePOS.ps1`, with `-CopyTo` the
   approved second place). Write the SHA-256 on the sheet and record it in Backup & Diagnostics.
2. Restore that backup into a `*_restoretest` copy (`Restore-BoutiquePOS.ps1`): counts must match the cutover database.
3. Register the daily backup task (`Register-BackupTask.ps1`) at the approved time.
4. This backup is the **rollback point** for the first day (section 7).

## 5. Access and devices

1. Staff Access: each person has their own login with the agreed role; shop grants match the staff list.
   Remove or switch off every rehearsal / demo login (Staff logins → Switch off).
2. Settings and first-day configuration: `W7_Configuration_Readiness.md` (every row ticked).
3. Printer: Test print (Settings → Test print) on the actual printer and paper; one numbered receipt reprint.
4. Scanner: Scanner test page with the shop's scanner and real labels.

## 6. Smoke check at the release commit (W7-03)

Run `node scripts/cutover/first-day-smoke.mjs` with `P23_EXPECT_SHA` = the release commit (full 40 characters),
the three roles' logins and each role's **approved shops** (`P23_OWNER_SHOPS = ALL`, `P23_MANAGER_SHOPS` /
`P23_CASHIER_SHOPS` = the approved shop codes from the staff list) and `P23_SHOP_INVENTORY` = **every** approved shop
code of the organization (so `ALL` is reconciled with the approved shop list). All three roles are required; a role the
approved release has no staff for is left out only by naming it in `P23_OMIT_ROLES` (never OWNER), and the omission is
recorded in the release record (W7-3). The result must be **PASS**: every mandatory check
passed. **FAIL** or **INCOMPLETE** (something missing, not run or not verified) = no trading; fix and run again. Then by hand (`W7_First_Day_Checklist.md` part A): one real sale at the counter, its receipt,
and the cashier's shift open. Admin centre → **This build** must show the release commit.

## 7. First trading day: observe, pause, roll back

**Watch** (Product Lead or Sreekanth on site or on call): Admin centre → Needs attention (failed, pending, not
recorded), Operation status, counter times, printer and scanner, cashier questions.

| Trigger | Action | Who decides |
|---|---|---|
| A bill result is "not recorded" | Admin centre: check the bill by its ID; resend with the same ID only (never retype the bill) | Cashier with manager |
| Printer or scanner fails | Continue with typed item search; reprint later (numbered copy); swap device (Support playbook 4.3) | Manager |
| Totals wrong after a posting type (for example returns or credit) | **Pause** that posting type: tell staff to stop it; continue normal cash billing if unaffected; record the case | Rollback decision owner |
| Server down and not back in 15 minutes, or database damaged | Restore the rollback point (section 4) into a new database, point the server at it, then **`W7_After_Rollback_Reconciliation.md`** (preserve the old database, list what was lost, re-enter in order before any new bill, reconcile, owner signs) before staff sign in again | Rollback decision owner |
| Opening balances found wrong | Do not edit invoices. Record the difference; correct only by an approved opening correction | Owner with CA |
| Repeated failures the team cannot explain | **Roll back to Xenia**: stop the new system, keep its database untouched for review, resume Xenia from the freeze export, keep paper bills of the day | Rollback decision owner |

Paper bill book stays at the counter all day for any pause. Rollback decision owner: **UNRESOLVED (customer to name)**.

## 8. End of day and declaring stable

1. Shift close for every counter; DayBook close for the shop; Daily Reconciliation (owner).
2. Compare: bills count and total against the cashiers' counts; cash in drawer; UPI/card tender totals.
3. Backup (scheduled task ran, or run it by hand) and record it.
4. "Stable" only when the day reconciles with no open Failed / Not recorded operations. Write the result and sign.
5. Warranty and support start on the agreed date (`W7_Support_Playbook.md`).

## 9. Not covered (needs separate approval)

Cloud hosting (no approved environment or cost boundary), payment confirmation with a bank, e-invoice / e-way bill,
WhatsApp sending, paid AI, automated payouts.
