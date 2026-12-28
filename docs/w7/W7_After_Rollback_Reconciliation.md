# W7 after-rollback reconciliation (before trading resumes)

Review of W7, Finding B (MANDATORY_GATE before customer cutover). Used whenever the restore part of
`W7_Cutover_Runbook.md` section 7 was done: the restored database lacks everything done **after the rollback point**
(the backup that was restored). Normal trading resumes only after this procedure ends in **RECONCILED**, or in
**NEEDS_SIGNOFF** with every manual line ticked and the owner's signature.

Tool: `scripts/cutover/after-rollback.mjs` (read-only; rules in `after-rollback-core.mjs`; tests in
`after-rollback.test.mjs`). Rehearsed on synthetic copies only until the Go decision.

## 1. Preserve the evidence (do not skip)

1. The database the shop was trading on (the **preserved** database) is **never** dropped, renamed over or reused.
   Write its name on the sheet.
2. Back it up as it is, and record the SHA-256 (Backup & Diagnostics):
   `.\Backup-BoutiquePOS.ps1 -DatabaseName <preserved database>`
3. Paper: collect the counter's paper bill book and every printed receipt / UPI slip from the rollback point onwards.
   They are the second source if the preserved database cannot be read.
4. Nobody signs in to the preserved database except the owner, for the reading in step 3 below.

## 2. Two servers, read-only for the tool

| Server | Database | Port | Who signs in |
|---|---|---|---|
| Preserved | the database the shop was trading on | **5299** (isolated, own JWT secret; steps printed by `Restore-BoutiquePOS.ps1`) | owner, for the tool only |
| Restored | the database restored from the rollback point | **5210** (the shop's normal server) | owner, for the tool; **no staff yet** |

Staff stay signed out of both until section 6. No new bill is made on the restored system before section 5.

## 3. List what was lost (the re-entry sheet)

```powershell
$env:P23_OLD_API = "http://localhost:5299/api"; $env:P23_NEW_API = "http://localhost:5210/api"
$env:P23_STORE = "<store id>"; $env:P23_OWNER_EMAIL = "<owner email>"
$s = Read-Host "Owner password" -AsSecureString; $env:P23_OWNER_PASSWORD = [System.Net.NetworkCredential]::new('', $s).Password; Remove-Variable s
$env:P23_CUTOFF = "2026-12-28T05:25:00Z"     # the restored backup's "Ran at (UTC)"; an earlier time is also safe
node scripts/cutover/after-rollback.mjs list
```

It reads every keyed posting (sales, returns, exchanges, receipts, supplier bills and payments, transfers, purchases)
and every audited business action (shift open / close, cash movements, stock entries and adjustments, collections,
expenses, settings and staff changes) at or after the cutoff on the **preserved** server, leaves out whatever is
already in the **restored** database (checked by operation key and audit row), and writes:

- `after-rollback-sheet-<time>.csv`: print it; one line per item to re-enter, **in time order**, with invoice number,
  shop, user, amount, tenders and items, and columns "re-entered as / by / checked";
- `after-rollback-sheet-<time>.json`: the same, for section 5.

Sign-ins, prints and diagnostics are counted only (nothing to re-enter). A **voided** bill is listed but not
re-entered. A posting that was **failed / pending / uncertain** is listed "confirm on the old system".

The sheet holds bill details (customer names and mobiles): keep it with the shop's records; never in Git or chat.
(`.gitignore` excludes these files.)

## 4. Re-enter, in order, before any new bill

1. Owner and manager go through the sheet **from the first line**. Non-bill lines first where they come first
   (for example the cashier's shift open), then each bill.
2. Each bill is re-entered at the same shop with the **same items, quantities, prices, customer and tenders** as on the
   sheet and the paper receipt.
3. **Invoice numbers:** the invoice counter was restored with the database, so re-entering the bills in the sheet's
   order gives them **the same invoice numbers** the customers already hold. Exchanges also take an invoice number
   for the new goods, so they too are re-entered in their place in the order. Any bill made out of order would give an
   issued number to a different bill. Therefore: no new bill until section 5 says the numbers match; if a number does
   not match, stop and ask the accountant before continuing (do not void or edit to "fix" numbers).
4. Write the new invoice number in "re-entered as", initial "by". Duplicate prevention: one line, one re-entry; a line
   already ticked is never re-entered; if unsure whether a line was saved, check it in Admin centre (find a record)
   before trying again.
5. Non-bill lines (shift, cash, stock, collections, supplier lines, settings or staff changes): re-enter by hand and
   tick. Opening balances are never re-entered this way (they are in the rollback point).

## 5. Reconcile

```powershell
node scripts/cutover/after-rollback.mjs compare scripts\cutover\after-rollback-sheet-<time>.json
```

| Check | Rule |
|---|---|
| Each bill | the restored system has a bill with the **same invoice number**, **same total, items and tenders** (MATCH); missing = NOT_REENTERED; different = MISMATCH (the number went to another bill) |
| Extra bills | no bill on the restored system after the cutoff that is not a re-entry from the sheet |
| Stock (W7-3) | at **every shop and godown**, for **every item**, stock on the restored system = stock on the preserved one (the same quantity in another place is a difference) |
| Customer dues (W7-3) | every customer's posted balance: restored = preserved |
| Supplier payables (W7-3) | every supplier's payable and unbilled receipts: restored = preserved |
| Tenders | cash / UPI / card totals of the re-entered bills = the sheet's |
| Complete reading (W7-3) | every list and report was read completely; a page missing, an answer not HTTP 200 or in an unexpected shape, or a total that changed while reading gives **NOT_RECONCILED** (or no sheet for `list`) - never a pass |

Result: **RECONCILED** (exit 0): bills, stock and tenders agree and nothing else was lost.
**NEEDS_SIGNOFF** (exit 2): bills agree; non-bill lines exist and must all be ticked. **NOT_RECONCILED** (exit 1):
stop, fix by re-entering what is missing (never by editing or voiding), run compare again.

Stock, dues and payables agree only when every line that moves them has been re-entered (purchases, returns,
collections, supplier payments too), so these checks also confirm the non-bill lines that move stock or money.

**Checked by hand and recorded in section 6** (no automated comparison yet): the shift cash and day book (expected
cash, cash movements, expenses), purchase quantities and costs line by line against the supplier documents, the tax on
re-entered supplier bills, and any settings or staff change on the sheet. Run `compare` with nobody posting on either
server.

## 6. Approval before trading resumes

| Item | Value |
|---|---|
| Preserved database name and backup SHA-256 | |
| Cutoff (rollback point) | |
| Sheet file, lines, bills re-entered | |
| Compare result and file | RECONCILED / NEEDS_SIGNOFF (all lines ticked) |
| Paper bills and receipts checked against the sheet | yes / no |
| Stock per place, customer dues, supplier payables (compare) | MATCH / MATCH / MATCH |
| By hand: shift cash and day book; purchase lines and tax; settings / staff lines | checked by, time |
| Owner: trading may resume (name, time, signature) | |
| Accountant informed if any invoice number did not match | |

Only after this signature do staff sign in and normal billing resumes.
