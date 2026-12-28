# W7 first-day checklist

Checks W7-02 (observation and handover) and W7-03 (role landing, shop context, sale / close, deployed identity).
Used in the rehearsal on synthetic data, and on the authorized first trading day only after the Go decision
(`W7_Cutover_Runbook.md` section 1). Tick each line, write who and when.

## A. Before the first customer (W7-03)

| # | Check | How | Result |
|---|---|---|---|
| A1 | Server ready, database connected | smoke script line `ready` | |
| A2 | Running build = release commit | smoke script line `build` (PASS); Admin centre → This build | |
| A2b | Smoke result is **PASS** (every mandatory check), not FAIL or INCOMPLETE | smoke script last line; JSON file kept | |
| A3 | Owner lands on Overview with all shops | sign in as owner; smoke `owner.shops` | |
| A4 | Manager sees only the granted shops | sign in as manager; shop switcher; smoke `manager.shops` | |
| A5 | Cashier lands on billing for the granted shop; owner-only screens refused | sign in as cashier; smoke `cashier.denied` (403) | |
| A6 | Business name and GSTIN on the receipt are this shop's entity | print one test receipt (Test print), then the first real bill | |
| A7 | Cashier opens a shift at the right shop and counter | My Shift → Open | |
| A8 | One sale: scan, pay, complete (F9), receipt prints, bill appears in the list | counter | |
| A9 | Reprint is numbered (copy 2) | Previous bills → Reprint | |
| A10 | Backup task registered and the last backup recorded | Backup & Diagnostics shows the backup; no warning on the owner dashboard | |

## B. During the day (W7-02)

| Time | Needs attention (failed / pending / not recorded) | Bills so far | Printer / scanner OK | Questions or issues (defect log ID) |
|---|---|---|---|---|
| 11:00 | | | | |
| 14:00 | | | | |
| 17:00 | | | | |
| 20:00 | | | | |

Any issue goes into `W7_Defect_Change_Log.csv` with a severity (Support playbook section 2).

## C. End of day

| # | Check | Result |
|---|---|---|
| C1 | Every shift closed; cash counted; variance explained | |
| C2 | DayBook closed for each shop | |
| C3 | Daily Reconciliation (owner): bills, tenders and cash agree | |
| C4 | No Failed or "not recorded" operation left open (Admin centre) | |
| C5 | Backup ran and is recorded | |
| C6 | Stable declared by: (name, time) | |

## D. Handover (W7-02)

| Item | Value |
|---|---|
| Release commit and CI run | |
| Support owner and contacts | Support playbook section 1 |
| Training done (names, roles, date) | Training guide sign-off |
| Backup schedule and second copy place | |
| Production access holders (owner logins, support access) | |
| Defect / change routing | Support playbook section 5 |
| Warranty start date | agreed in writing |
| Customer signature | |
