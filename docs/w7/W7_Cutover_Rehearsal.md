# W7 cutover and rollback rehearsal (synthetic, laptop)

Check W7-01 (rehearsal part). **Synthetic data only, on copies. The demo database `boutiquepos_c1` is only read
(backed up), never changed.** About 40 minutes. Results go on the sheet at the end.

Two copies are used (both names contain `restoretest`, as the restore script requires):

| Copy | Plays the part of |
|---|---|
| `boutiquepos_c1_cutover_restoretest` | the shop's new database on cutover day |
| `boutiquepos_c1_rollback_restoretest` | the database restored from the rollback point |

## R0. Start state
1. Stop every backend window. Code folder on the release commit:
   `git checkout main; git pull origin main; git rev-parse HEAD` (write the SHA = **release commit**).
2. One DB password for the steps that need it (hidden):
   ```powershell
   $sec = Read-Host "DB password" -AsSecureString; $env:PGPASSWORD = [System.Net.NetworkCredential]::new('', $sec).Password; Remove-Variable sec
   ```

## R1. Make the "shop database" (from today's demo backup)
```powershell
.\Backup-BoutiquePOS.ps1                                     # backup of the demo database (read only)
.\Restore-BoutiquePOS.ps1 -BackupFile .\backups\<that file>.sql -TargetDb boutiquepos_c1_cutover_restoretest
```
Counts must say the copy equals the demo database.

## R2. Freeze
Write the freeze time. Make sure no backend is running (`Get-Process BoutiquePOS.API` shows nothing).
(Xenia freeze is simulated: write "Xenia stopped, last bill RH-0000".)

## R3. Start the server on the shop database (quiet log)
New window:
```powershell
cd backend
$sec = Read-Host "DB password" -AsSecureString; $pw = [System.Net.NetworkCredential]::new('', $sec).Password
$env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=boutiquepos_c1_cutover_restoretest;Username=postgres;Password=$pw"
Remove-Variable pw, sec
${env:Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command} = "Warning"
dotnet run --project BoutiquePOS.API
```
Start the frontend as usual. Sign in as the owner.

## R4. Final openings (synthetic files in `docs/w7/rehearsal-fixtures/`)
1. Products → add one item: name **W7 Rehearsal Paint**, SKU **W7REH-01**, no stock.
2. Opening Data Import, in order: `1_customers.csv` → `2_suppliers.csv` → `3_customer_dues.csv` →
   `4_supplier_dues.csv` → `5_opening_stock.csv`. Preview, then Import, each.
3. Reconcile:

| Item | File total | On screen after import |
|---|---|---|
| Customer dues | 750.00 (7000700001) | Reports → Customer Balances |
| Supplier dues | 2,500.00 (W7 Rehearsal Supplier) | Reports → Supplier Payables |
| Opening stock | 10 × 200 = 2,000.00 at C1 | Stock by place (C1); Valuation |
| Purchases from opening dues | 0.00 | Business Reports → summary purchases |

4. Import `3_customer_dues.csv` again: every row **Already imported**.

## R5. Rollback point
Back up the shop database (this is the "after openings" rollback point):
```powershell
.\Backup-BoutiquePOS.ps1 -DatabaseName boutiquepos_c1_cutover_restoretest
```
Write its SHA-256.

## R6. Smoke check at the release commit
Third window (code folder), as in the comment at the top of `scripts/cutover/first-day-smoke.mjs`, with
`$env:P23_EXPECT_SHA = (git rev-parse HEAD)`, the three demo logins, the approved shops (`ALL`, `C1`, `C1` for the
demo staff) and `$env:P23_SHOP_INVENTORY` = every shop code shown on the owner's **Shops & Counters** page (W7-3). Expected: result **PASS** (every mandatory check passed).
Then by hand: cashier opens a shift, makes one cash sale of W7REH-01 (qty 1), prints the receipt. Admin centre →
**This build** shows the release commit.

## R7. Rollback drill
Simulate "the day went wrong after the sale":
1. Stop the backend (Ctrl+C in the R3 window). Write the time (**rollback start**).
2. Restore the rollback point into the rollback copy, comparing with the shop database:
   ```powershell
   .\Restore-BoutiquePOS.ps1 -BackupFile .\backups\<R5 file>.sql -TargetDb boutiquepos_c1_rollback_restoretest -SourceDb boutiquepos_c1_cutover_restoretest
   ```
   Expected: counts equal **except** rows made after the rollback point: the R6 shift and sale (shifts, sales, sale
   items, payments, stock ledger) and audit rows of the sign-ins. That sale would be re-entered from the paper bill.
3. Start the backend on `boutiquepos_c1_rollback_restoretest` (as R3, other database name). Run the smoke check
   again: PASS. Stock by place C1 for W7REH-01 shows 10 (the sale is not in the rollback point). Write the time
   (**rollback ready**). Rollback time = ready − start.
4. Keep both copies. Go on with R8.

## R8. After-rollback reconciliation (W7-2, review Finding B)
The cutover copy is now the **preserved** database (it has the R6 shift and sale); the rollback copy is the
**restored** one. Follow `W7_After_Rollback_Reconciliation.md`:
1. Back up the cutover copy (`.\Backup-BoutiquePOS.ps1 -DatabaseName boutiquepos_c1_cutover_restoretest`).
2. Start an isolated server on the cutover copy at port 5299 (steps printed by the restore script), keep the
   rollback copy's server on 5210.
3. `node scripts/cutover/after-rollback.mjs list` with `P23_CUTOFF` = the R5 backup's "Ran at (UTC)". Expected: one
   bill (the R6 sale) plus the shift open, in time order.
4. On the rollback copy (5210): cashier opens the shift, re-enters the sale exactly as on the sheet. Expected: the
   **same invoice number** as R6.
5. `node scripts/cutover/after-rollback.mjs compare <sheet.json>`. Expected: the bill MATCH, stock MATCH, tenders same;
   result NEEDS_SIGNOFF (the shift line is ticked by hand), then the owner signs the section 6 table.
6. Stop both servers. Start the normal backend on the demo database again.

## Sheet (send this back)

| Step | Result | Value |
|---|---|---|
| Release commit | | |
| R1 copy equals demo | PASS / FAIL | |
| R2 freeze time, single writer | | |
| R4 reconcile (4 rows) and re-import "Already imported" | | |
| R5 rollback point SHA-256 | | |
| R6 smoke (JSON file) and sale / receipt / This build | | |
| R7 counts differ only by the R6 shift, sale and sign-ins; smoke PASS on the rollback copy; stock back to 10 | | |
| R7 rollback time (minutes) | | |
| R8 sheet lines; re-entered invoice number = original; compare result | | |

Evidence: the two smoke JSON files, the restore summaries (copy from the window), screenshots of the reconcile
screens and This build. Never attach `.sql` backups or receipts with passwords; neither contains one, but backups
stay local.
