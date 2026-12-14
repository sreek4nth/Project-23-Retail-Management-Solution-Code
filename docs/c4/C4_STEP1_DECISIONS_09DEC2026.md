# C4 Runbook Step 1 — existing decisions and already-tested findings

**DRAFT — FOR MAINTAINER REVIEW — NOT A C4 CLOSURE DECISION.**
Prepared 09 Dec 2026 under runbook Step 1 ("avoid retesting or redesigning
work that already has sufficient evidence"). Each item gives the evidence
already on record, what it does and does not prove, and a recommended
disposition. The **maintainer/owner decides**; nothing here is recorded as
accepted until they do (runbook Section 7: the maintainer approves
reporting-policy dispositions and the historical-credential decision).

Status words used exactly as runbook Section 2 requires: *implemented*,
*test passed* (with run and date), *browser exercised*, *owner accepted*,
*deferred by owner*. Source-reading done in this pass is labelled
*source-verified* and is not a test result.

Every "test passed" below is a **prior** run. Step 1.2 asks for
confirmation "from the actual current build": that is Part 0.5 of
`C4_FINAL_EXECUTION_SCRIPT_08DEC2026.md`; the named tests below are the
ones to look for in that run's results.

---

## 1.1 P0-C — manager resolution of an Unknown refund

| | |
|---|---|
| As-written scenario (runbook gap table) | "Manager-resolution path and 24 Nov evidence exist. Review existing evidence and make acceptance decision; do not recreate test data unless incomplete." |
| Evidence on record | (a) 24 Nov 2026 16:23: walkthrough reservation `48cc3cc8-…` (₹418.95, demo data) resolved to **Failed** through the application by the walkthrough owner (`C4_VALIDATION_RESULTS.md`, "P0-C final evidence"). (b) 26 Nov: 398/398 backend, including `StaleAttempt_SweptToUnknown_ThenManagerResolvesToFailed_NoRefund_AuditRecorded_TerminalState`, `…ResolvesToSettled_RecordsOneRefund`, `ResolveUnknown_ToSettled_PersistsAuditLogRowInPostgres`, and the cashier 403 authorization test. (c) Manager UI located in `ReturnDetailPage.tsx`; backend `RequireManager`. |
| What it proves | Browser exercised (Failed path, once); test passed for Failed, Settled, audit persistence, terminal state, cashier denial (26 Nov run). |
| What it does not prove | The 24 Nov browser run has **no audit row** (the audit action was added 26 Nov). The **Settled** outcome was never browser exercised. |
| Recommendation | **ACCEPT** P0-C on the combined record: the audit gap of the 24 Nov run is covered by the 26 Nov PostgreSQL audit test on the same handler, and the runbook says not to recreate data unless incomplete. Condition: the named tests pass again in Part 0.5. If the maintainer wants a browser Settled run, it is one extra check (Part D, D.5). |
| Maintainer decision | ☐ Accept ☐ Accept with condition ☐ Re-execute — reason: |

## 1.2 P0-B, A02, A03 — confirm prior tests on the current build

| Item | Defect-register finding | Tests now in the tree (source-verified) | Last recorded run | Recommendation |
|---|---|---|---|---|
| P0-B GST-independent void | "No regression tests for voiding when GST config is absent or replaced" (`C4_DEFECT_REGISTER.md`, follow-up findings) | `C4_P0_5_SaleVoid_Tests`: `Void_WhenNoActiveGstConfigurationExists_StillReversesCorrectly`, `Void_AfterActiveGstConfigurationReplaced_UsesSaleSnapshot_NotNewConfig` | Included in the owner-reported 453/453 (08 Dec); no separate named record | The finding's requested tests exist. **ACCEPT** once Part 0.5 shows both by name as passed. |
| A02-F01 shift ownership (HTTP 403) | "Potential gap in checking shift ownership during close" | `CloseShift_Tests.Close_ByDifferentCashier_IsForbiddenAndLeavesShiftUnchanged`, `Close_ByManager_ForAnotherCashiersShift_Succeeds`; five HTTP cases in `C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests` | 03 Dec addendum: "inspected and source-traced only"; then inside 453/453 | **ACCEPT** once Part 0.5 shows them by name. |
| A02-F02 atomic audit | Audit written after commit could be lost | `Close_AuditInsertFails_RollsBackTheWholeCloseAtomically`, `Close_Success_PersistsAuditRowWithCorrectActorAndEntityDetails`, and the `RecordCashMovement_Tests` pair | Same as above | **ACCEPT** once Part 0.5 shows them by name. |
| A03 exchange | Rollback gap; live bidirectional exchange reported | `ProcessExchange_SettlementTests` (22) incl. `Concurrent_TwoExchanges_OneUnitReplacementStock_LoserRollsBackReturnLegEntirely` (executed 03 Dec, 1/1) | 03 Dec targeted run + 453/453 | Tests: accept on Part 0.5. **New since:** the frontend did not send the retry key the backend supports — fixed 08 Dec (G-12, 5 new unit tests pass). Live retry still to be shown: Part D, D.10/D.11. |

## 1.3 Reporting meanings

FD-09 itself is in GitHub Issue #5 and is not in this repository; the
comparison below is against ADR-006 and the code. **No code change is
proposed for the figures themselves.** One labelling question is raised.

| Meaning | What the code does now (source-verified) | ADR / prior record | Recommendation |
|---|---|---|---|
| Posted return vs refund settlement | Sales report deducts **every** `SaleReturns` row in the date range at `TotalRefundableAmount`, whatever its `Status` (Pending / Approved / Refunded / Completed). A return reduces Net Sales when it is posted, not when the refund is paid. The drawer is affected only by Confirmed refunds (Daily Reconciliation / expected cash). | Defect-register follow-up: "report deducted a Pending return of ₹418.95 … confirm whether pending returns should affect net sales before refund completion." ADR-002 separates the return (entitlement) from the refund (settlement). | Keep. Sales = what was sold and taken back; cash = what moved. Owner to confirm this definition. |
| Sale-side gross tender vs net cash | Sales report "Payment Mode Split" = sum of tenders on non-voided sales in range. Not reduced by refunds. Actual drawer cash is the shift's expected cash (float + cash sales − cash refunds + cash collections − cash supplier payments ± movements). | Follow-up: "₹3,778.95 cash: gross cash sales or net cash retained?" | It is **gross tender received on sales**. The number is right; the heading does not say so. See G-15. |
| Exchange credit vs customer payout | An exchange posts a return (deducted as a return) and a replacement sale (counted in Gross) tendered partly with `ExchangeCredit`, which appears in Payment Mode Split as its own non-cash line and is excluded from cash. No cash leaves the drawer for the credited part. | ADR-007 | Keep. |
| Pending / Unknown electronic refund | Not counted in drawer cash until Confirmed (P1-E); not a separate line in the Sales report. | P1-E; P0-C | Keep. |
| Gross / Net include GST | `GrossRevenue` = `GrandTotal` (incl. GST); `NetSales` = Gross − returns at refundable value (incl. GST). The page shows "Gross Sales", "Returns", "Net Sales" with no mention of tax. For the Golden Day this page would show Net Sales ₹236, which is the published *net trade incl. GST*; the published *net revenue excl. GST* (₹200) is not on this page. | ADR-006 Known gaps: "Sales report mixes tax into GrossRevenue (left unchanged to protect C1-C3 behaviour)." | Do not change the arithmetic (C1–C3 behaviour). Owner to choose whether to relabel (G-15). |

**G-15 proposed minimal fix (not applied).** Frontend text only, in
`SalesReportPage.tsx`: "Gross Sales (incl. GST)", "Returns (incl. GST)",
"Net Sales (incl. GST)", heading "Payment Mode Split — tenders received on
sales (before refunds)", and the subtitle "Returns are deducted when
posted, at their refundable value." No backend, API or export change.
Runbook Step 6 permits correcting a mislabelled figure; held for the owner
because it is the reporting-definition decision listed in Step 1.3.

| Maintainer decision on 1.3 | ☐ Definitions accepted as above ☐ Apply G-15 labels ☐ Other: |
|---|---|

## 1.4 SEC-3 — historical development credential

| | |
|---|---|
| Recorded state | Fallback DB password removed from 29 test files; value **remains in git history** since C2; rotation / history rewrite "owner decision pending" (`C4_DEFECT_REGISTER.md`, SEC-3). JWT secret and DB password moved to user-secrets (D-SEC-1/2 RESOLVED). |
| What Step 1.4 needs | Proof the historical password **no longer works**, or a rotation. History cleanup is a separate owner decision — no force-push. |
| Check (owner machine, not run) | Script Part 0.7. Do not paste the value into any document or log. |
| Recommendation | If the old password still authenticates to any PostgreSQL instance: rotate it (`ALTER USER postgres PASSWORD '<new>';`, update user-secrets and your `ConnectionStrings__DefaultConnection`), then re-run 0.7 to show it fails. Record only "old credential rejected on <date>". History rewrite: owner decides separately; the recommended default is **no rewrite** once the credential is dead, since a rewrite changes every commit hash this engagement has cited. |
| Maintainer decision | ☐ Credential rejected — closed ☐ Rotated on ___ ☐ History rewrite requested (separate task) |

---

**Step 1 PASS condition (runbook):** each old item ACCEPTED, PROVEN FAILED,
or owner-dispositioned with evidence; no unresolved usable credential.
Current state: all four have evidence and a recommendation; **none is yet
dispositioned** and SEC-3 needs the 0.7 check.
