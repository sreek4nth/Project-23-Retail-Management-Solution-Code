# C4 Evidence Index

Pointers to the actual evidence behind every claim in
`C4_VALIDATION_RESULTS.md` and `C4_DEFECT_REGISTER.md`, so a reviewer can
go straight to the source rather than trusting the summaries.

## Documents in this pack
| Document | What it's for |
|---|---|
| `C4_P0_CORRECTIONS_CHANGESET.md` | The detailed, chronological working log â€” every run, every log filename, every decision point, in the order it happened. This is the primary source; everything else in this pack is derived from it. |
| `C4_IMPLEMENTATION_AND_MIGRATIONS.md` | What changed, file by file, per defect ID, plus the migration list |
| `C4_VALIDATION_RESULTS.md` | Test run summary table and what's covered at each level |
| `C4_DEFECT_REGISTER.md` | Every defect found, root cause, fix, status |
| `C4_MANUAL_UI_WALKTHROUGH.md` | The script for the authenticated browser walkthrough |
| `C4_REVIEW_AND_CLOSURE.md` | Maps every item in @me2unni's review to its current status |
| `C4_HANDOVER_MANIFEST.json` | Machine-readable summary of the above, for tooling |

## Logs referenced by the changeset (on Aliya's machine, not in this repo)
`c4p0_build.log`, `c4p0_tests.log`, `c4_full_tests.log`, `c4p0_migrate.log`
â€” named in `C4_P0_CORRECTIONS_CHANGESET.md` Run 1/Run 2. These were pasted
into the conversation at the time but were not committed as files; if they
still exist locally they're worth attaching to this pack, otherwise the
changeset's transcription of their relevant output is what's recorded.

## Migrations (reviewed before apply â€” see "Reviewed?" column in
`C4_IMPLEMENTATION_AND_MIGRATIONS.md`)
All five are in `backend/BoutiquePOS.Infrastructure/Migrations/` in the
repo, each as a normal EF Core migration pair
(`<timestamp>_<Name>.cs` + `.Designer.cs`), plus the updated
`BoutiqueDbContextModelSnapshot.cs`.

## Test files added or materially changed this pass
- `BoutiquePOS.Tests/C4_P0_6_ShiftAttribution_Tests.cs` (8 tests)
- `BoutiquePOS.Tests/C4_P0_5_PriceOverride_Tests.cs` (8 tests)
- `BoutiquePOS.Tests/C4_P0_5_SaleVoid_Tests.cs` (9 tests)
- `BoutiquePOS.Tests/C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests.cs` (12 tests)
- `BoutiquePOS.Tests/DashboardSummary_Tests.cs` (NEW-6: DashboardController policy + voided-sale exclusion)
- `BoutiquePOS.Tests/RequestDamagedStockToken_Tests.cs` (NEW-7: approval-token issuer for DisposeStock - valid PIN, wrong purpose n/a since purpose is derived, cross-tenant manager rejected, wrong PIN, non-approval transition rejected); `DisposeStock_Tests.cs` updated to seed real payload hashes instead of a dummy string
- `BoutiquePOS.Tests/OpenShift_Tests.cs`, `GetAndListShifts_Tests.cs`,
  `DailyReconciliation_Tests.cs`, `VerifyManagerPinHandlerTests.cs`,
  `CreditLimitChangeApproval_Tests.cs` â€” adjusted for the above
- `frontend/boutiquepos-web/src/services/billing/priceOverride.test.ts` (3 tests)

## Final automated test count
**360 / 360 passed, 0 failed, 0 skipped** (Run 11, 19 Nov 2026; latest full backend suite against `boutiquepos_c1`, target `net10.0`). Run 10 remains historical evidence at 356/356; see `C4_VALIDATION_RESULTS.md` for the run-by-run history.

Frontend revalidation on 19 Nov 2026: `npm run build` succeeded (TypeScript and Vite), and `npm run test` passed **79/79 across 11 files**. Vite emitted non-fatal deprecation and large-chunk warnings.

A separate targeted run of SaleVoid and HTTP authorization tests passed 21/21 (9 + 12), 0 failed, 0 skipped. This targeted result is separate and must not be added to either full-suite total.

## Manual UI walkthrough evidence â€” PARTIALLY COMPLETED (19 Nov 2026)

The authenticated browser walkthrough was started against the live app using
the `c4-walkthrough` tenant.

| Part | Result |
|---|---|
| 0 â€” Catalog setup | Successful |
| 1 â€” Shift opening | Successful; cashier shift opened with â‚¹500 float |
| 2 â€” Price override and sale | Successful; manager-approved override from â‚¹1,500 to â‚¹1,200 |
| 3 â€” Sale void | Not completed. Sales Report exposes aggregate data without invoice navigation; direct invoice access failed because GST configuration was unavailable |
| 4 â€” Second sale | Successful; invoice `INV/26-27/0002`, total â‚¹1,680 |
| 5 â€” Return | Return created with manager PIN; status Pending; refund remained Unknown |
| 6 â€” Unknown refund resolution | Manager resolution UI was not available. Backend resolution endpoint exists; maintainer follow-up required |
| 7 â€” Shift close and variance | Not completed |
| 8 â€” Final Sales Report | Not completed |

**Refund safety:** No cash was handed to the customer. No successful refund
settlement is claimed. The Unknown refund remains unresolved and must be
handled by an authorized manager through the maintainer-provided workflow.

The `c4-walkthrough` tenant data is intentionally retained as evidence.
Parts 7 and 8, and browser validation of the six Section C screens, remain
outstanding. This is partial browser evidence, not a completed walkthrough.
## Known gaps in this evidence pack (disclosed, not hidden)
- SEC-3: the compromised password remains in git history; no rotation or
  history rewrite has been performed (explicitly left to the repo owner).
- NEW-2 (exchange accounting): design doc only
  (`C4_ADR_007_Exchange_As_Return_Plus_Sale.md`), not implemented.
- VAL-SEC-01/02 is a representative probe set (12 tests), not an
  exhaustive authorization matrix across every endpoint.
- The remaining items listed under "Known limited-coverage items" in `C4_DEFECT_REGISTER.md` (voided-sale visibility in purchase history and VOID on thermal reprint) remain outside automated test coverage.

## 03 December 2026 — A02/A03 reconciliation addendum

This addendum reconciles the evidence index against the current source
identity. It supersedes the "NEW-2 (exchange accounting): design doc
only... not implemented" line in "Known gaps" above, which is now stale.
It does not alter the 24 November historical walkthrough record anywhere
in this pack.

**Source identity**
- Current HEAD: `d00fb9fadfa5a741454c53aea80263a41b16533e` (27 Nov 2026,
  "fix(c4): guard refund attempt ownership and recovery overlap").
- The working tree carries substantial **uncommitted** changes on top of
  that HEAD: 15 files, +4038/-1585 lines (6 backend production files, 7
  backend test files, 2 frontend files), covering A02-F01, A02-F02, the
  A03 exchange rewrite plus its new rollback regression test, the daily
  reconciliation business-date fix, and the frontend GST-inclusive fix.
  These are not part of HEAD and have not been committed.

**A02-F01 (ShiftsController 400 -> 403) and A02-F02 (atomic audit)**
Both are present in the working tree (uncommitted). `ShiftsController`'s
`FromResult<T>` helper maps `shift_close_forbidden` /
`cash_movement_forbidden` to HTTP 403, leaving every other failure code at
400. `CloseShift_Handler` / `RecordCashMovement_Handler` now call
`AuditLogService.LogInTransaction` before `SaveChangesAsync` instead of
the prior post-commit `LogAsync`. All required tests are present in
`C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests.cs`,
`CloseShift_Tests.cs` and `RecordCashMovement_Tests.cs`. **Inspected and
source-traced only; not independently executed in this engagement** (no
dotnet/PostgreSQL access in the reviewing environment).

**A03 (exchange accounting) — supersedes the stale NEW-2 entry above**
Implemented in `ProcessExchange_Handler.cs` (uncommitted), not merely a
design doc. The previously open atomic-rollback coverage gap is now
covered by
`Concurrent_TwoExchanges_OneUnitReplacementStock_LoserRollsBackReturnLegEntirely`
in `ProcessExchange_SettlementTests.cs`. **This test was run locally by
the repo owner against `boutiquepos_c1` and passed: 1 total, 1 passed, 0
failed, 0 skipped, 14.2s, build succeeded with 16 warnings.** This is the
only item in this addendum confirmed by an actual local run; everything
else described in this addendum was source-inspected, not executed.

**P0-C**
No new P0-C work in this pass. The synthetic manager-UI Unknown -> Failed
evidence the maintainer asked for is the existing "P0-C final evidence (26
Nov 2026, update)" section of `C4_VALIDATION_RESULTS.md` — reused as-is,
not regenerated. The 24 November historical walkthrough record is
unchanged.

**Repomix snapshot discrepancy (disclosed, not resolved)**
The maintainer's review cites `C4_2026-11-30_P0C_A02_repomix.xml` (945
files). No file by that name exists anywhere in this repository's git
history or current working tree. The nearest file actually present is the
untracked `C4_2026-12-02_A02-validation_repomix.xml` (944 files by exact
count) — a different filename and date than the one cited. A new
snapshot, `C4_2026-12-03_A02-A03-handover_repomix.xml` (949 files,
8,869,570 bytes, SHA-256
`d8a8c706ce68112aa9a8f808b45e71aa87a4b4ad02e9dd535b7e7ee5dcd39b8e`), was
generated 03 Dec 2026 from the current working tree (HEAD + the
uncommitted changes above), using the same exclusion convention as prior
snapshots plus one added exclusion for transient
`vitest.config.ts.timestamp-*` build artifacts. This discrepancy is
reported here for the repo owner/maintainer to reconcile — it has not
been resolved or guessed at.

This addendum does not claim maintainer acceptance or C4 closure.

## 04 December 2026 - A03 idempotency fix + outstanding-item reconciliation

Full detail lives in the new 04 December 2026 section of
`C4_REVIEW_AND_CLOSURE.md`, not duplicated here. Summary: the focused
20-test ProcessExchange_SettlementTests run initially returned 18/20
(both idempotency-replay tests failing with an empty stored response);
root-caused to ProcessExchange_Handler never writing its response back into
the claimed posted_operations row (CompleteSale_Handler's working pattern
does this, ProcessExchange_Handler did not); fixed to match that pattern.
The repo owner reports 20/20 passing after the fix. Source-inspection also
found the shift-close cross-user authorization item (outstanding item #8 in
the review-and-closure document) was already fixed and tested in commit
`d334d8c`, and added a missing ADR 002 addendum documenting the already-
implemented RefundConfirmationStatus distinction (P1-E). No dotnet/
PostgreSQL access was available in this engagement; nothing beyond the one
repo-owner-run test above is claimed as executed.

## 07 December 2026 - A04/A05 traceability + verified 32/32 combined test result

Full detail lives in the new 07 December 2026 section of
`C4_REVIEW_AND_CLOSURE.md`, not duplicated here. Summary: A04 ("server-
authoritative quotation and UI consistency") traced to ProcessExchangePage.tsx's
documented client-preview-vs-server-reconciliation design and closed with a
new regression test; A05 ("historical GST configuration and void
regression") traced to real outstanding item 2 / P0-B and closed with two new
regression tests, after a test-fixture (not application) defect in one of
them was caught, root-caused, and fixed. Commits: `0e0810f` (new tests),
`a5d7767` (test-fixture fix). The repo owner reports the combined test suite
at 32/32 passing, 0 failures, 0 skips, build succeeded with 20 pre-existing
warnings - this is the first evidence in this engagement covering the full
combined suite rather than one focused subset. No dotnet/PostgreSQL access
was available in this engagement; nothing beyond the repo-owner-reported
32/32 result above is claimed as executed. A06 through A12 were searched for
across all tracked C4 documentation and not found under any description;
none were invented, and they are recorded as undefined pending the
maintainer's own clarification. This entry does not claim C4 closure.
 Item 2/P0-B is treated as closed by this
evidence; item 4/P0-D/NEW-2 is only partially closed by it - the backend
settlement and idempotency logic is now tested and verified, but that item's
own definition requires validation of the complete linked return-plus-new-sale
workflow, which needs integrated/UI-level acceptance evidence this backend-only
test run does not provide, and which remains blocked for the same reason as
items 1, 3, and 9 (frontend dev server unreachable in this engagement).
## 08 December 2026 — Step 2 HTTP workflow tests + reported full regression

Full detail lives in the new 08 December 2026 section of
`C4_REVIEW_AND_CLOSURE.md`, not duplicated here. Summary: a new test file,
`backend/BoutiquePOS.Tests/C4_Step2_HttpWorkflow_Tests.cs` (uncommitted,
untracked - not staged or committed in this engagement), was authored across
several review rounds and adds six HTTP-level tests: Daily Reconciliation
tenant/store isolation, Damaged Stock approval-token authorization and
disposal, Customer Balances CSV formula-sanitization/UnagedBalance, Reports
role-policy and tenant isolation across all nine `/api/reports/*` endpoints,
UPI refund confirmation workflow, and Exchange HTTP idempotency. Two
test-fixture defects (not application defects) were found and fixed before
any result was recorded: (1) `ReadFromJsonAsync<T>()` calls lacked the
`JsonStringEnumConverter` the server's responses require, throwing
`JsonException` before any assertion ran; (2) `Encoding.UTF8.GetString(bytes)`
does not strip a leading UTF-8 BOM, breaking the Customer Balances CSV
header-line assertion. Both are test-only fixes.

**Repo owner's own local run, reported 08 December 2026:** the six new Step 2
tests pass **6/6**; full backend regression passes **453/453, 0 failed, 0
skipped**; build succeeded. No dotnet/PostgreSQL access was available in
this engagement; nothing beyond the repo-owner-reported results above is
claimed as executed.

**Frontend figures carried over, not re-verified in this engagement:**
Vitest 111/111, TypeScript check, and production build were reported at the
Step 2 handoff (the Antigravity session relayed into this chat), not run or
independently confirmed here. This discrepancy is disclosed, not resolved:
this evidence pack's own last directly-recorded frontend figure remains
**79/79** (19 Nov 2026, above), which was itself already flagged as not
re-verified against later Sidebar/MyShiftPage/report-page changes. The
111/111 figure has not been reconciled against that 79/79 figure, and no new
frontend test run is claimed by this entry.

This entry does not claim C4 closure.
