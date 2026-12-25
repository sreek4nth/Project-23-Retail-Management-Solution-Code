# W6-3 performance: representative load and proposed targets

**Status:** the scripts and the method are ready. The measured numbers come from the laptop run and go to the review
repository as evidence. **No target here is approved.** The targets below are *proposed* for the customer to accept or
change after seeing the numbers on the real shop computer (GAP-W5-002, DEC-10). A local laptop run is not production
evidence.

All data is synthetic: item codes start with `SYNV-`, customer mobiles with `70000`. The scripts refuse any address
that is not `localhost`. The password is typed with `Read-Host -AsSecureString` (hidden on screen); it is never printed or written.

## 1. Build the volume (owner)
```powershell
$env:P23_API = "http://localhost:5210/api"; $env:P23_STORE = "c4-walkthrough"; $env:P23_EMAIL = "owner@c4walkthrough.test"
$sec = Read-Host "Password" -AsSecureString; $env:P23_PASSWORD = [System.Net.NetworkCredential]::new('', $sec).Password; Remove-Variable sec
$env:P23_ITEMS = "3000"; $env:P23_CUSTOMERS = "2000"
node scripts/load/seed-volume.mjs
```
Adds the categories and brands it needs, then imports the items (with stock) and the customers through the normal
import screens' APIs (preview, then import). Running it again adds nothing. The preview and import times are printed.

## 2. Add bills (cashier, with an open shift)
```powershell
$env:P23_EMAIL = "cashier@c4walkthrough.test"; $sec = Read-Host "Password" -AsSecureString; $env:P23_PASSWORD = [System.Net.NetworkCredential]::new('', $sec).Password; Remove-Variable sec
$env:P23_CODE = "SYNV-00001"; $env:P23_COUNTERS = "4"; $env:P23_BILLS = "50"
node scripts/load/counter-load.mjs
```
This is the W5.1 counter load: lookup, scan, posting and the exactly-once checks (retry, two at once, lost answer).

## 3. Time the reads (owner)
```powershell
$env:P23_EMAIL = "owner@c4walkthrough.test"; $sec = Read-Host "Password" -AsSecureString; $env:P23_PASSWORD = [System.Net.NetworkCredential]::new('', $sec).Password; Remove-Variable sec
$env:P23_USERS = "3"; $env:P23_REPEAT = "10"
node scripts/load/read-load.mjs
Remove-Item Env:P23_PASSWORD
```
Measures: item search, scan lookup, customer search, dashboard, business summary / items / documents for the month,
stock at the main place, sales report, stock valuation, customer balances, catalog export (CSV), day book, operation
list and a 2000-row opening-import preview. Each prints count, errors, p50, p95 and slowest, and is written to
`scripts/load/read-load-results-*.json` with the machine and settings (git-ignored; copy it to the review repo).

## 4. Proposed targets (NOT approved)
| Measure | Proposed p95 | Notes |
|---|---|---|
| Scan lookup (exact code) | 300 ms | at the counter, 4 counters billing |
| Item search | 500 ms | |
| Bill posting (1 line, UPI) | 1 s | 4 counters at once, exactly once |
| Dashboard | 2 s | owner, group scope |
| Month business reports / sales report | 3 s | at the seeded volume |
| Catalog export (CSV) | 10 s | 3000 items |
| Opening-import preview, 2000 rows | 10 s | dry run |

Each row is classified only by what was measured: **PASS** (p95 within the proposed value, no errors), **PARTIAL**
(within it but with errors, or measured at a lower volume), **NOT_RUN** (not measured). A proposed value becomes a
requirement only when the customer approves it; until then the gate stays open.

## 5. Not covered here
- The customer's real hardware, network and data volume (to be repeated there).
- Load on a hosted server (needs the approved hosting; W6 deployment boundary).
- Printing and device timing (W5.1 device checks).
