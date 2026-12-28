# W7 preparation (cutover support and warranty)

Prepared under the W6 review of 26 Dec 2026 ("W7 - independent preparation authorized"). **Actual customer cutover
is not authorized.** Everything here is rehearsed on synthetic copies until the written Go decision.

| File | Use | Check |
|---|---|---|
| `W7_Cutover_Runbook.md` | Go / No-Go, freeze, final openings, backup, access, smoke, first day, pause and rollback | W7-01 |
| `W7_Cutover_Rehearsal.md` + `rehearsal-fixtures/` | Laptop rehearsal of freeze, openings, smoke and rollback on copies | W7-01 (rehearsal) |
| `W7_First_Day_Checklist.md` | Before the first customer, during the day, end of day, handover | W7-02, W7-03 |
| `W7_Support_Playbook.md` | Contacts, severity, common situations, defect / change routing | W7-02 |
| `W7_Defect_Change_Log.csv` | Defect and change log (header only) | W7-02 |
| `W7_Training_Guide.md` | Cashier, manager and owner sessions on the deployed screens; sign-off | NR-25, UX-08 |
| `W7_Configuration_Readiness.md` | First-day configuration to be filled from approved values | G-15 |
| `W7_Release_Notes_RC.md` | What the candidate does, what changed, known limitations | G-03, G-04 |
| `W7_After_Rollback_Reconciliation.md` | After a restore: preserve, list what was lost, re-enter in order, reconcile, sign before trading | W7-01 (Finding B) |
| `W7_Barcode_Administration.md` | Add, correct or remove a barcode of an existing item; pack barcodes; scanner behaviour | GAP-W7-003 (W7-4) |
| `../../scripts/cutover/first-day-smoke.mjs` | Read-only smoke check; release PASS only when every mandatory check passed (expected commit, required roles bound to the release roles, approved shops, ALL reconciled with the shop inventory) | W7-03 (Finding A, W7-3) |
| `../../scripts/cutover/after-rollback.mjs` | Read-only re-entry sheet and reconciliation after a rollback (W7-3: complete reading, stock per shop and godown, customer dues, supplier payables) | W7-01 (Finding B, W7-3) |
