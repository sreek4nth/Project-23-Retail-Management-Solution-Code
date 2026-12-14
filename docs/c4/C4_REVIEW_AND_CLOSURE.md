# C4 Review & Closure

Maps every item from @me2unni's C4 progress review (section A: P0, section D: disclosed gaps) to its current status, incorporating the November 25, 2026 manual walkthrough and source review.

## Section A — P0 (Money/Correctness) items

| Review item | Status | Evidence |
|---|---|---|
| P0-1: refund amount on multi-unit/discounted returns | Closed — fixed & tested | `C4_DEFECT_REGISTER.md` P0-1; 360/360 (Run 11, 19 Nov) |
| P0-2: duplicate SaleItemId validated independently | Closed — fixed & tested | P0-2 |
| P0-3: unique-index violation on second reservation's settlement | Closed — fixed & tested | P0-3 |
| P0-4: caller-supplied refund amount | Closed — fixed & tested | P0-4 |
| P0-5: ₹1,000 cashier return limit, manual price override, void of a posted sale | Closed at handler/DB level. November 25 UI evidence: manager-approved price override from ₹1,500 to ₹1,200 exercised; posted sale `INV/26-27/0007` successfully voided through the browser, with ₹1,344 cash hand-back confirmed in the UI and void audit/stock restoration verified in the database. The specific ₹1,000 cashier return-limit exception path remains unverified. GST-absent/replaced void regression scenarios remain outstanding. | P0-5a/b/c; `C4_MANUAL_UI_WALKTHROUGH.md`; `C4_VALIDATION_RESULTS.md` |
| P0-6: shift/store cash attribution | Closed at handler/DB level. November 25 partial UI evidence: Cashier and Owner shifts opened; the Cashier shift was closed with a simulated ₹500 count matching expected cash. The Owner shift remains open. Cash movements, reopen, physical cash count and broader ownership authorization remain unverified. | P0-6; `C4_MANUAL_UI_WALKTHROUGH.md` |

## Section D — disclosed gaps / further findings

| Item | Status |
|---|---|
| NEW-1: role-string comparison bug | Closed — fixed & tested |
| NEW-2: exchange accounting incomplete | Open, by design — replacement side deferred to ADR 007. No complete linked return-plus-new-sale workflow has been validated. |
| NEW-3: generic errors / wrong refund endpoint in UI | Closed — fixed & tested |
| NEW-4: expired tokens blocking re-issue | Closed — fixed & tested |
| NEW-5: manager-PIN approvals not tenant-scoped | Closed — fixed, tested, and HTTP-verified |
| NEW-6: DashboardController 403 for StoreManager/Cashier and voided sale exclusion | Closed — fixed & tested (`DashboardSummary_Tests`; 360/360 Run 11) |
| NEW-7: DamagedStock approval-token issuer missing; handler did not verify payload hash | Closed — fixed & tested (`RequestDamagedStockToken_Tests`; 360/360 Run 11) |
| NEW-8: Sidebar Reports section shown to every role despite ReportsController's RequireOwner policy | Closed at code/typecheck level. Browser validation remains outstanding. |
| NEW-9: customer-balances CSV export missing UnagedBalance column | Closed — fixed & tested |
| NEW-10: CS0108 warning, NU1903 advisory (`Microsoft.OpenApi` 2.0.0) | Closed — fixed & tested |
| SEC-3: hard-coded dev DB password | Working tree fixed; Git history still contains it — rotation/rewrite is an owner decision, not performed. |
| EVID-1: suspect prior 294/294 report | Resolved as a byproduct of P0-3; original discrepancy not separately root-caused |

## Required deliverables from the review

| Deliverable | Status |
|---|---|
| Regression tests for every P0 fix | Historical Run 11: 360/360 backend tests passed. Separate targeted run: 21/21 (SaleVoid 9 + HTTP authorization 12). See `C4_VALIDATION_RESULTS.md`. |
| Defect dispositions | Recorded in `C4_DEFECT_REGISTER.md`; review follow-ups remain open. |
| Fresh handover documentation | Existing handover pack updated through its component documents; manifest reconciliation remains required. |
| HTTP-level security tests (authorization + tenant isolation) | Historical VAL-SEC-01/02 evidence: 12/12 passing. Representative probes, not an exhaustive endpoint matrix. |
| Authenticated UI walkthrough (screen -> API -> DB -> report) | Limited walkthrough Parts 0–8 completed on 25 Nov 2026. Product/variant, shifts, price override sale, sale void, second sale, return/refund, first Cashier shift close and Sales Report reconciliation were exercised. This does not complete the original full operational scope. See `C4_MANUAL_UI_WALKTHROUGH.md` and `C4_VALIDATION_RESULTS.md`. |
| Section C shopkeeper-facing screens | Built in Run 10; Run 11 frontend build succeeded and tests passed 79/79. Browser validation of the six Section C screens remains outstanding. |

## What "closed" means here, precisely

A row above is "Closed" only when: the code change exists, a migration (if any) was reviewed before being applied and has been applied to `boutiquepos_c1`, and a test exercising the fix is part of the historical full-suite result. Browser evidence is separately identified and does not imply broader workflow acceptance.

Historical automated test totals are preserved as recorded in Run 11 (19 Nov 2026). The November 25 manual walkthrough is additional evidence and is not an automated test run.

## Outstanding before this can be called fully closed

1. P0-A — Full operational UI coverage. The November 25 walkthrough covered a limited set of workflows. Purchasing, receipts/bills, customer credit/collections, damaged stock, shift cash movements/close/reopen, and full failure/recovery scenarios still require explicit validation.
2. P0-B — GST-independent sale detail and void. Source inspection found no direct active GST configuration dependency in the sale-detail and void handlers, and historical invoice snapshot tests cover absent/replaced GST configuration for invoice reads. Explicit void regression tests for absent and replaced active GST configuration remain outstanding. Runtime verification is required.
3. Unknown refund manager-resolution workflow. Resolved, pending maintainer acceptance. The manager-facing UI exists in `frontend/boutiquepos-web/src/pages/returns/ReturnDetailPage.tsx`, and its roles match the backend RequireManager policy on POST /api/returns/resolve-refund. The older walkthrough Unknown refund (demo data, no physical cash) was resolved to Failed through the application on 24 Nov 2026 by the Walkthrough Owner account, not by direct database mutation. It has no audit row because the resolution audit action was added on 26 Nov 2026. See C4_VALIDATION_RESULTS.md, P0-C final evidence.
4. P0-D / NEW-2 — Exchange accounting. The complete linked return-plus-new-sale workflow remains open under ADR 007. Maintainer implementation and validation or an explicit owner-approved safe restriction are required.
5. P1-E — Refund accounting distinctions. Clarify and document the distinction between recorded adjustments, physical cash paid, and electronic refunds requiring manual settlement.
6. P1-F / SEC-3 — Credential history. The development DB password remains in Git history. The repository owner must decide on credential rotation/invalidation and history cleanup.
7. Sales Report definitions. Confirm whether Pending returns should reduce net sales before refund completion and whether Payment Mode Split represents gross cash sales or net cash retained after refunds.
8. Shift-close authorization. Source review raised a potential shift ownership check gap. Maintainer review and an appropriate authorization test are required. No cross-user close attempt was performed.
9. NEW-8 / Section C browser validation. Browser-click-through validation of the six Section C screens remains outstanding.
10. Evidence and handover. Complete the remaining validation matrix (including VAL-TRADE-03..08, VAL-REPORT-01..04 and VAL-SEC-01..02), reconcile the handover manifest with actual evidence, and obtain formal reviewer approval.
11. Tenant-data disposition. The `c4-walkthrough` tenant data in `boutiquepos_c1` remains intentionally retained as evidence. Do not clean it up without explicit approval.

## P0-C evidence reconciliation - 26 November 2026

The full backend test suite passed on 26 November 2026: 397/397 tests, zero failures and zero skipped tests; after the Failed-path and audit tests were added, 398/398 (see C4_VALIDATION_RESULTS.md, P0-C final evidence). The strengthened Cashier authorization test also passed independently (1/1). It verifies that a valid Cashier attempt to resolve an Unknown refund receives HTTP 403 and leaves the reservation in Unknown state, with no resolution timestamp or refund transaction.

The manager-facing UI is in `frontend/boutiquepos-web/src/pages/returns/ReturnDetailPage.tsx` (Resolve refund, Settled/Failed, mandatory reason, UPI reference). The earlier search of `frontend/src` looked in the wrong folder. The backend `POST /api/returns/resolve-refund` endpoint enforces the RequireManager policy, which allows the same roles as the UI.

The older walkthrough Unknown refund (reservation `48cc3cc8-bd1d-4323-be2f-13ddee2e4282`, demo data, no physical cash) was resolved to Failed through the application on 24 Nov 2026 by the Walkthrough Owner account. No direct database mutation was used. It has no audit row because the resolution audit action was added on 26 Nov 2026. Seeded automated recovery tests are separate evidence.

These results update P0-C test evidence only. They do not close the remaining C4 requirements or change the formal acceptance decision.

## Current decision

C4 is NOT approved for closure. C5 remains blocked.

The November 25 walkthrough improves the browser evidence for price override, posted-sale void, shift opening/closure, return/refund and Sales Report reconciliation. It does not satisfy all P0-A workflows, close the Unknown refund, complete exchange accounting, or validate all Section C screens.

Formal C4 acceptance requires closure or explicit owner-approved disposition of the outstanding items above, complete supporting evidence, and reviewer approval.

## A02-F01 / A02-F02 / A03 reconciliation addendum — 03 December 2026

Appended below the existing closure decision above without altering it,
and without altering the 24 November historical walkthrough record
referenced earlier in this document. The decision above — C4 NOT
approved for closure, C5 blocked — is unchanged by this addendum.

**Source identity**
- Current HEAD: `d00fb9fadfa5a741454c53aea80263a41b16533e` (27 Nov 2026,
  "fix(c4): guard refund attempt ownership and recovery overlap").
- 15 files of **uncommitted** changes sit on top of that HEAD
  (+4038/-1585 lines): 6 backend production files, 7 backend test files,
  2 frontend files, covering A02-F01, A02-F02, the A03 exchange rewrite
  plus its new rollback regression test, the daily reconciliation
  business-date fix, and the frontend GST-inclusive fix. None of this is
  committed.

**A02-F01 (HTTP 403) and A02-F02 (atomic audit)**
Both corrections the maintainer asked for are present in the working
tree, with the exact test coverage requested (cross-cashier 403 with no
side effects, manager access retained, tenant isolation, audit-insert
failure rolling back the whole financial operation). **Inspected and
source-traced only in this engagement; not independently executed**
(no dotnet/PostgreSQL access available here).

**A03 (exchange accounting)**
Implemented, not design-doc-only. The one previously open gap — atomic
rollback when a failure occurs after the return leg is processed but
before the replacement sale commits — is now covered by
`Concurrent_TwoExchanges_OneUnitReplacementStock_LoserRollsBackReturnLegEntirely`
in `ProcessExchange_SettlementTests.cs`. **This one test was LOCALLY
EXECUTED by the repo owner against `boutiquepos_c1`: 1 total, 1 passed, 0
failed, 0 skipped, 14.2 seconds, build succeeded with 16 warnings.**
Everything else in this addendum (A02-F01, A02-F02, and the rest of A03)
was inspected and source-traced only, not executed.

**P0-C**
No new work this pass. The synthetic manager-UI Unknown → Failed evidence
requested by the maintainer is the existing 26 November P0-C final
evidence already in this document and in `C4_VALIDATION_RESULTS.md`,
reused as-is. The 24 November historical walkthrough record is unchanged.

**Repomix snapshot discrepancy — disclosed, not resolved**
The maintainer's review cites `C4_2026-11-30_P0C_A02_repomix.xml` (945
files); no such file exists in this repository's history or working
tree. The nearest file present is the untracked
`C4_2026-12-02_A02-validation_repomix.xml` (944 files), a different name
and date. A new snapshot, `C4_2026-12-03_A02-A03-handover_repomix.xml`
(949 files, 8,869,570 bytes, SHA-256
`d8a8c706ce68112aa9a8f808b45e71aa87a4b4ad02e9dd535b7e7ee5dcd39b8e`), was
generated 03 Dec 2026 from the current working tree. This discrepancy is
reported for the repo owner/maintainer to reconcile; it has not been
resolved or guessed at.

This addendum does not claim maintainer acceptance or C4 closure.

## 04 December 2026 - Outstanding-item reconciliation + A03 idempotency fix

Source-level inspection only in this engagement (no dotnet/PostgreSQL access
available here); the repo owner independently ran the backend test suite
locally (see below) where a claim depends on actual execution.

**A03 - idempotency defect found and fixed.** The focused 20-test
ProcessExchange_SettlementTests run (repo owner's machine, this session)
initially returned 18/20 passing: both idempotency replay tests failed with
`Stored response for this operation key is empty`. Root cause: unlike
CompleteSale_Handler (which builds its response, writes it into the claimed
posted_operations row, then commits), ProcessExchange_Handler's claimed row
was never updated with the real response after a successful posting - its
ResponseJson stayed permanently empty. Fixed by restructuring
ProcessExchange_Handler.cs's final steps to match CompleteSale_Handler's
established pattern exactly: build the response, UPDATE the posted_operations
row's ResponseJson inside the same transaction, then SaveChanges/Commit. The
repo owner reports all 20 ProcessExchange_SettlementTests now pass,
including both previously-failing idempotency tests.

**Reconciling this document's own outstanding-items list (03 Dec 2026
version) against the current working tree:**

- **Item 4 (P0-D / NEW-2, exchange accounting):** substantially closed by
  the A03 work above, pending the repo owner's own full local test/build run
  as the authoritative confirmation (not re-asserted as closed here, since
  no execution was possible in this engagement).
- **Item 8 (shift-close authorization):** this document's own list describes
  this as outstanding ("no cross-user close attempt was performed"), but
  that is now stale. `CloseShift_Handler.cs` already has the ownership check
  (`shift.CashierUserId != _user.UserId && !IsManagerOrAbove` ->
  `shift_close_forbidden`), and `CloseShift_Tests.cs` already has
  `Close_ByDifferentCashier_IsForbiddenAndLeavesShiftUnchanged` (403-
  equivalent, zero side effects: shift stays Open, no ShiftClose row, zero
  audit entries) and `Close_ByManager_ForAnotherCashiersShift_Succeeds`
  (manager override positive path). Both were committed in `d334d8c`
  ("fix(c4): A02-F01 cross-cashier HTTP 403 + A02-F02 atomic audit
  persistence"), the same commit that fixed the equivalent gap for Returns
  (A02-F01). This item should be reclassified Closed - fixed & tested; no
  code change was needed in this engagement, only this correction to the
  record.
- **Item 5 (P1-E, refund accounting distinctions):** the code-level
  distinction (`RefundConfirmationStatus`: Confirmed / PendingConfirmation /
  FailedConfirmation on `RefundTransaction`) was already fully implemented,
  but its own doc comments pointed to a "P1-E note" in
  `C4_ADR_002_Refund_Reservation_Model.md` that did not actually exist. Added
  the missing addendum there this session, documenting the three states, who
  sets them and when, and the rule that any consumer reporting money that has
  actually left the shop must read `ConfirmationStatus`, not merely
  `RefundReservation.State == Settled`. No behavior change.
- **Item 7 (Sales Report definitions):** both open questions now have a
  definitive, code-grounded answer (from `GetSalesReport_Handler.cs`), not
  yet an owner decision on whether the behavior is correct:
  1. **Pending returns DO currently reduce NetSales before refund
     completion.** The report's return query (`_db.SaleReturns.Where(r =>
     r.TenantId == tenantId && r.ReturnDate >= fromDt && r.ReturnDate <=
     toDt)`) applies no filter on `SaleReturn.Status` at all - every return
     row (Pending, Approved, Refunded, or Completed) is summed into
     `ReturnValue` and subtracted from `NetSales` purely by `ReturnDate`
     falling in the requested range, the instant the return is created.
  2. **Payment Mode Split represents gross sale-side receipts, not net cash
     retained after refunds.** It is built only from `_db.Payments` rows
     joined to sales in range; it has no join to `RefundTransactions` or any
     refund payment mode, so refunds paid out in any mode are never
     subtracted from it.

  This engagement did not change either behavior - per the maintainer's
  explicit instruction not to introduce an alternative financial model. The
  owner/maintainer still needs to decide whether either of these is the
  intended definition; this entry records the actual current behavior so
  that decision can be made from fact rather than assumption.
- **Items 1, 3, 9 (P0-A full UI coverage, Unknown-refund UI acceptance,
  NEW-8 browser validation):** remain genuinely blocked in this engagement.
  The frontend dev server was not reachable (connection failed on
  localhost:5173) when checked via the built-in browser this session - both
  the backend API and frontend dev server need to be running on the repo
  owner's own machine before any of this browser-dependent validation can
  proceed.
- **Items 2 (P0-B runtime verification), 6 (P1-F/SEC-3 credential history),
  11 (tenant-data disposition):** unchanged. Item 6 in particular remains an
  explicit owner decision (git history rewrite is destructive and was not
  attempted). Item 11's `c4-walkthrough` tenant data was not touched.
- **Item 10 (evidence/handover reconciliation):** this addendum is a step
  toward it, not its completion - the validation matrix
  (`VAL-TRADE-03..08`, `VAL-REPORT-01..04`) and handover manifest still need
  reconciling against whatever the repo owner's own local test run confirms.

**This addendum does not change the current decision above: C4 is NOT
approved for closure, C5 remains blocked.** Item 8 is the only item moving to
Closed as a result of this pass; everything else either needed only
documentation (P1-E, Sales Report facts) or remains genuinely open pending
either an owner decision or runtime/browser access this engagement did not
have.

## 07 December 2026 - A04/A05 traceability, verified test evidence, item 2 closure

Per the maintainer's explicit instruction to treat A04 and A05 as authorized
final corrections, trace them to actual requirements before implementing,
and not invent A06-A12, this entry records what was found and done.

**A04 - "server-authoritative quotation and UI consistency".** No defect,
gap, or requirement by this name or description exists anywhere in this
repo's tracked documentation (searched across all of `docs/c4/*.md` for
"quotation", "server-authoritative", "UI consistency", "client-side calc",
"recalculat" - no match). It was instead traced to a real, concrete
mechanism in the codebase: `ProcessExchangePage.tsx` computes a client-side
preview of the replacement grand total (G) via `calculateSale()`, and its
own header comment already documents the risk explicitly: "a reconciliation
error can still surface on submit for other reasons (price changed between
preview and submit, etc.), in which case the cashier adjusts the tender and
retries." Source inspection of `ProcessExchange_Handler.cs` confirmed the
server genuinely recomputes the replacement grand total fresh from the
replacement variant's current database row on every request (never from
anything the client sends) and rejects a now-stale client tender via
`PaymentValidator.GetReconciliationError`. This was already architecturally
correct; what was missing was a regression test proving it. Added
`StalePreviewPrice_ServerRecomputesG_RejectsNoLongerReconcilingTender` to
`ProcessExchange_SettlementTests.cs` (commit `0e0810f`): seeds a return and
replacement, changes the replacement's price after the simulated preview but
before submit, and asserts the server rejects the stale tender with its own
freshly computed amount, with zero side effects persisted.

**A05 - "historical GST configuration and void regression".** Traces
exactly to real outstanding item 2 (P0-B) above and to
`C4_DEFECT_REGISTER.md`'s EVID/P0-B entry: "no explicit regression tests for
voiding when active GST configuration is absent or replaced." Source
inspection of `VoidSale_Handler.cs` (full read, not excerpted) confirms it
never queries `GstConfigurations` at all - it only ever reads the sale's own
posted snapshot (`Sale.GrandTotal`, `SaleItem.UnitCostSnapshot`). Added two
regression tests to `C4_P0_5_SaleVoid_Tests.cs` (commit `0e0810f`):
`Void_WhenNoActiveGstConfigurationExists_StillReversesCorrectly` and
`Void_AfterActiveGstConfigurationReplaced_UsesSaleSnapshot_NotNewConfig`.

**Test-fixture defect caught and fixed before verification.** The second
test initially failed one assertion (`Assert.False(...IsActive)` on the
superseded GST configuration) because the test mutated a GstConfiguration
entity after a shared seeding helper's trailing `ChangeTracker.Clear()` had
already detached it - an EF Core sequencing bug in the test itself, not in
`VoidSale_Handler` (the handler's own correctness was already proven by this
same test's other assertions - GrandTotal, CashReturned, stock reversal -
which passed before the fix). Fixed in commit `a5d7767` by re-fetching the
entity as freshly tracked before mutating it. Root cause and fix were
reported in full before any change was made, per instruction.

**Verified evidence (repo owner's own local run, reported 07 December
2026):** combined test suite 32/32 passing, 0 failures, 0 skips. Build
succeeded (20 pre-existing warnings, unrelated to this change). This is the
first evidence in this engagement covering the full combined suite rather
than a single focused subset, and it supersedes the earlier 20/20-ProcessExchange-only
report from 04 December.

**Item reclassification based on this verified evidence:**

- **Item 2 (P0-B runtime verification)** moves from "unchanged" to
  **Closed - tests added, and the repo owner's own local run confirms both
  new void-regression tests (and the rest of the combined suite) pass.**
  This closes the one remaining piece of item 2 that source inspection alone
  could not settle.
- **Item 4 (P0-D/NEW-2 exchange accounting)** - previously "substantially
  closed pending the owner's own test confirmation." That confirmation is
  now in hand for the backend settlement and idempotency logic: the 32/32
  combined result includes the full 20-test `ProcessExchange_SettlementTests`
  suite (A03 settlement + idempotency) plus the new A04 stale-preview
  regression, all passing. This closes the backend-logic portion of item 4.
  It does **not** by itself close item 4 as originally defined above: that
  definition requires validation of "the complete linked return-plus-new-sale
  workflow" (NEW-2) - broader than backend test coverage, and in the same
  family as the integrated UI/browser validation items 1, 3, and 9 require,
  which this engagement could not perform (frontend dev server unreachable).
  Reclassified **Partially closed - backend settlement and idempotency logic
  tested and verified; integrated (UI-to-backend) acceptance evidence for the
  complete exchange workflow remains outstanding**, not simply "Closed."

**A06 through A12: not invented, marked undefined.** No identifier A06, A07,
A08, A09, A10, A11, or A12 - under any description - exists anywhere in this
repo's tracked documentation, defect register, ADRs, or closure records.
Per the maintainer's explicit instruction not to invent requirements or
implementation tasks for these, none were created. If the maintainer's email
intended these to map onto one or more of outstanding items 1, 3, 6, 7, 9,
10, or 11 above, that mapping is not stated anywhere traceable from this
repository and needs the maintainer's own clarification before any work
against those labels can proceed. They are recorded here as **Undefined -
no traceable requirement found; owner/maintainer clarification needed**,
not as declined, not as deferred, and not as implied-and-skipped.

**This does not change the decision at the top of this document, and C4
closure is not being claimed here.** What changes is the disposition of
item 2, from open/partially-evidenced to closed-with-evidence, and of item 4,
from open to partially closed (backend logic only - see above for what
still remains outstanding on item 4).
Items 1, 3, 6, 7, 9, 11 remain exactly as classified in the 04 December
entry (blocked on frontend/browser access, or genuine owner decisions, or
facts-only documentation). Item 4 moves to partially closed, not fully
closed, for the reason given above - its backend logic is now evidenced,
but its own definition's "complete linked workflow" validation is an
integrated/UI-level requirement this engagement's 32/32 backend test run
does not satisfy on its own. Item 10 (evidence/handover reconciliation) is
advanced by this entry and the matching Evidence Index and Handover
Manifest updates alongside it, but full reconciliation of the validation
matrix (`VAL-TRADE-03..08`, `VAL-REPORT-01..04`) against this combined
32/32 result has not been separately re-walked line by line in this pass,
and is not claimed as complete.
## 08 December 2026 - Step 2 HTTP workflow tests + reported full regression

A new test file, `backend/BoutiquePOS.Tests/C4_Step2_HttpWorkflow_Tests.cs`,
was authored this session (uncommitted, untracked - not staged or committed)
adding six HTTP-level tests on top of the existing
`C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests.cs` harness:

1. **Daily Reconciliation** - tenant/store isolation: confirms
   `DailyReconciliationService`'s sales/returns/credit/void lines are
   filtered by the caller's own tenant regardless of a supplied storeId.
2. **Damaged Stock** - approval-token authorization and disposal roundtrip,
   including that the consumed `ApprovalToken.ReferenceEntityId` matches the
   exact disposed `InventoryStock.Id`.
3. **Customer Balances CSV** - BOM, header row, formula-injection
   neutralization (`CsvSanitizer`), and the `UnagedBalance` column (NEW-9).
4. **Reports** - `[Authorize(Policy = RequireOwner)]` enforcement (Cashier
   *and* StoreManager both rejected) and tenant-isolated JSON data across all
   nine `ReportsController` endpoints (Sales, Stock Movement, Product
   Analytics, Customer Analytics, Tax/HSN, Supplier Payables, Inventory
   Valuation, Margin, Customer Balances) - previously only Sales had any
   HTTP-level test.
5. **UPI refund confirmation** - role policy, the confirm workflow, and that
   a rejected second (terminal-state) confirmation attempt leaves the
   `RefundTransaction` row byte-for-byte unchanged.
6. **Exchange HTTP idempotency** - 201 / replay-header / 409-on-changed-payload,
   and exactly-one-row-each persisted across `SaleReturn`, `ExchangeTransaction`,
   and the replacement `Sale`.

**Test-fixture defects found and fixed before any result was recorded** (not
application defects): `ReadFromJsonAsync<T>()` was called with no
`JsonSerializerOptions`, so System.Text.Json's default (numeric) enum
handling could not parse the server's string-serialized enums (the global
`JsonStringEnumConverter` registered in `Program.cs`), throwing
`JsonException` before any assertion executed - affected the Exchange and
UPI tests. Fixed by adding one shared `JsonSerializerOptions`
(`JsonSerializerDefaults.Web` + `JsonStringEnumConverter`) and passing it to
every `ReadFromJsonAsync<T>()` call in the file. Separately,
`Encoding.UTF8.GetString(bytes)` does not strip a leading UTF-8 BOM (unlike
`StreamReader`/`File.ReadAllText`), leaving U+FEFF as the literal first
character of the decoded Customer Balances CSV text and breaking the
header-line equality assertion; fixed with `.TrimStart('\uFEFF')` after
decoding.

**Repo owner's own local run, reported 08 December 2026:** the six new Step
2 tests pass **6/6**; full backend regression passes **453/453, 0 failed, 0
skipped**; build succeeded. An earlier Antigravity-reported backend result
of **447/447** was relayed at the Step 2 handoff but was not directly
recorded in any existing evidence document until this entry; it predates and
is distinct from today's 453/453 repo-owner-run result, and the two are not
reconciled against each other here - only today's 453/453 is treated as the
current, repo-owner-verified figure. No dotnet/PostgreSQL access was
available in this engagement; nothing beyond the repo-owner-reported results
above is claimed as executed.

**Frontend figures carried over, not re-verified in this engagement:**
Vitest 111/111, TypeScript check, and production build were reported at the
Step 2 handoff and are relayed here, not run or independently confirmed in
this engagement. This evidence pack's own last directly-recorded frontend
figure remains 79/79 (19 Nov 2026, `C4_EVIDENCE_INDEX.md`), itself already
flagged there as not re-verified against subsequent changes. The 111/111
figure has not been reconciled against that 79/79 figure.

**Impact on outstanding items (see the numbered list above):**

- **Item 4 (P0-D/NEW-2, exchange accounting)** stays **Partially closed**,
  unchanged from 07 December. The new Exchange HTTP idempotency test adds
  API-level evidence (201/replay/409/exactly-one-persisted) but is not the
  integrated return-plus-new-sale workflow validation item 4's own
  definition still requires.
- **Item 9 (NEW-8/Section C browser validation)** stays **unchanged** -
  still open. The new Reports test strengthens *backend* evidence that
  `ReportsController` enforces `RequireOwner` across all nine endpoints
  (previously only Sales was HTTP-tested), but browser/UI validation of the
  Sidebar's role gate itself is still not performed and remains outstanding.
- **Item 10 (evidence/handover reconciliation)** is advanced further by this
  entry - the representative HTTP authorization/tenant-isolation probe set
  (previously 12 tests, VAL-SEC-01/02) is expanded by six more tests across
  Daily Reconciliation, Damaged Stock, Customer Balances, all nine Reports
  endpoints, UPI confirmation, and Exchange idempotency - but the validation
  matrix (`VAL-TRADE-03..08`, `VAL-REPORT-01..04`) has still not been
  separately re-walked line by line against this result, and this is not
  claimed as an exhaustive authorization matrix.
- All other items (1, 2, 3, 5, 6, 7, 8, 11) are unaffected by this entry and
  remain exactly as classified on 07 December.

**This does not change the decision at the top of this document: C4 is NOT
approved for closure, C5 remains blocked.**
## 08 December 2026 (continued) - UI evidence reassessment + submission package

The repo owner reports personally completing, live in the application, the
assigned product seller workflow and both exchange-value comparison
directions (reported as "G greater than S" and "G less than S"). No
document or source file in this repository uses the phrase "product seller
workflow" (checked across docs, backend, and frontend); it is recorded
verbatim, unmapped to any specific item below, rather than guessed at. On
terminology: ADR-007 and the implementation (`ProcessExchange_Handler.cs`,
`ProcessExchangePage.tsx`) use only **G** and **R** for this comparison;
no "S" quantity exists anywhere in this repository. This entry preserves
the repo owner's own "S" wording rather than silently substituting "R",
while noting R is the only quantity this comparison could reasonably refer
to, since ADR-007 defines exactly two compared quantities.

Reassessed against each item's own literal, as-written criteria (not a
general "more of the app was exercised" claim):

**Item 1 (P0-A)** - its listed gaps (purchasing, receipts/bills, customer
credit/collections, damaged stock, shift cash movements/close/reopen,
failure/recovery) do not include product/catalog creation or the exchange
workflow. Checked against its literal criteria: **unaffected, remains
open.**
**Item 3 (Unknown-refund UI acceptance)** - its criterion is maintainer
sign-off on the 24 Nov in-app resolution; neither new scenario touches
refund resolution. Checked against its literal criterion: **unaffected,
remains exactly as classified.**
**Item 9 (NEW-8 Section C browser validation)** - its criterion names six
specific screens (Margin, Tax/HSN, Customer Balances, Supplier Payables,
Daily Reconciliation, Damaged Stock); neither new scenario is one of them.
Checked against its literal criterion: **unaffected, remains open, blocked
on live frontend access.**
**Item 4 (exchange accounting)** - its criterion is "the complete linked
return-plus-new-sale workflow," which ADR-007 defines as exactly two
settlement directions (R > G, section 5.2; G > R, section 5.3). Both are
reported completed live. **Reclassified: Closed on reported integrated UI
evidence, covering both of ADR-007's defined settlement directions;
recorded as reported by the repo owner, the same convention applied to
every other owner-reported result in this pack, pending the maintainer's
own formal acceptance of this record.**
**Item 5 (P1-E)** - unchanged from 04 December: documented via the
ADR-002 addendum, **awaiting formal owner/maintainer reclassification, not
labeled completed or closed here.**

A full consolidated submission package for maintainer review -
`docs/c4/C4_C5_SUBMISSION_08DEC2026.md` - has been prepared alongside this
entry, drawing together this document, the Evidence Index, Golden Day
Reconciliation, Validation Results, Defect Register, and the UI walkthrough
without restating or altering any of them.

**This does not change the decision above: C4 is NOT approved for
closure, C5 remains blocked.**
