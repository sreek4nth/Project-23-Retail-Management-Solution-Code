# C4 Defect Register

Scope: every defect found during the C4 P0 remediation pass (branch
`phase-c4-costing`), triggered by @me2unni's C4 progress review. Status
reflects what has actually been run, per `C4_P0_CORRECTIONS_CHANGESET.md`
(the detailed working log this register summarizes) and
`C4_VALIDATION_RESULTS.md`.

Legend: **Fixed & tested** = handler/DB-level test passes, included in the
latest full run. **Fixed, HTTP-tested** = also verified through the real
API pipeline. **Fixed, UI untested** = code + DB-level tests pass but has
not yet been driven through the browser.

| ID | Severity | Item | Root cause | Fix | Status |
|---|---|---|---|---|---|
| P0-1 | Money/Correctness | Refund amount wrong on multi-unit/discounted returns | `ProcessReturn_Handler`: `ReturnQuantity * UnitPrice`, ignoring allocated invoice discount and rounding proportions on tax snapshots | New `ReturnAllocator` (cumulative-target 2dp rounding) + shared `ReturnQuoteBuilder`; amounts taken from the posted line's `TaxableAmount`/`GstAmount`. Same fix in `ProcessExchange` and `GetReturnableSaleItems.MaxRefundableAmount` | **Fixed & tested** |
| P0-2 | Money/Correctness | Duplicate SaleItemId rows validated independently, could over-return | Step 4 validation loop compared each row to returnable qty in isolation | Rows consolidated by SaleItemId before validation; one SaleReturnItem + reservation per original line; FOR UPDATE lock added to ProcessExchange | **Fixed & tested** |
| P0-3 | Correctness | Second line's refund settlement violated a unique index | `RefundTransactions.SaleReturnId` was globally unique, but one return can have >1 reservation to settle | Unique index narrowed to a partial `(RefundReservationId IS NULL)` legacy case + non-unique `(TenantId, SaleReturnId)`; `SaleReturn.RefundTransaction` -> `RefundTransactions` (1:N); new `POST /returns/{id}/settle` | **Fixed & tested** |
| P0-4 | Money/Correctness | Caller could set an arbitrary refund amount | `SettleRefund`/`ResolveUnknownRefund` trusted `request.RefundAmount` | Amount must equal `ReservedAmount`, checked server-side before any state change; legacy whole-return refund refused once reservations exist | **Fixed & tested** |
| P0-5a | Money/Correctness | ₹1,000 cashier return limit not enforced anywhere | No limit in code, no approval purpose | `ShopConfiguration.CashierReturnApprovalLimit` (default 1000.00) + `ApprovalPurpose.ReturnLimitException`, manager-PIN token bound to the sale/lines/total, atomically consumed in ProcessReturn | **Fixed & tested**; UI untested (see walkthrough) |
| P0-5b | Money/Correctness | No way to sell at other than catalogue price | Not implemented | `CompleteSaleLineInput.OverrideUnitPrice`; any override forces manager approval (payload-hash bound to each overridden price); `sale_items.ListUnitPriceSnapshot` records catalogue price; GST/totals computed on sold price | **Fixed & tested**; UI untested |
| P0-5c | Money/Correctness | A posted sale could not be corrected except via a return (wrong authority limit, stays in sales/tax totals) | Not implemented | `SaleVoid` entity + `POST /sales/{id}/void-token` and `/void`; whole-sale only, only while its shift is open; reverses stock/cash/credit, excludes the sale from every report | **Fixed & tested**; UI untested |
| P0-6 | Money/Correctness | Shift/store cash attribution inferred by actor+date, not persisted | No `ShiftId` on money documents; `ComputeExpectedCashAsync` inferred by CashierUserId over a 30-day window; a second same-day shift double-counted the first | `ShiftId` persisted on sales/refund_transactions/customer_collections/supplier_payments at posting time via `ShiftGuard` (cash postings require an open shift); expected cash computed strictly by ShiftId; one store per shop pinned on first `OpenShift` | **Fixed & tested**; UI untested |
| NEW-1 | Correctness | Credit-limit request/reject denied every real manager | Code/tests compared role to literal `"Manager"`/`"Owner"`, but tokens carry `StoreManager`/`BoutiqueOwner` | `RoleNames.IsManagerOrAbove`; 13 test fakes corrected | **Fixed & tested** |
| NEW-2 | Scope/Design | Exchange accounting incomplete (no GST on replacement, difference not tendered, replacement cost not consumed) | Not implemented for the replacement side | Returned side fixed (P0-1/2). Replacement side deferred to a dedicated ADR (`C4_ADR_007_Exchange_As_Return_Plus_Sale.md`) — **design doc only, not implemented** | **Open — deferred, design doc exists** |
| NEW-3 | UX/Correctness | Generic axios errors shown to user; refund UI used legacy whole-return refund and offered refunds on exchanges | No response-error handling in `apiClient`; `ReturnDetailPage` called the wrong endpoint | `api/apiError.ts`; ReturnDetail settles reservations only, lists all refunds, hides refund option on exchanges | **Fixed & tested** |
| NEW-4 | Correctness/Availability | Expired, unconsumed approval tokens blocked re-issuing a new one for the same entity (DB unique violation -> HTTP 500) | Filtered unique index on `(ReferenceEntityType, ReferenceEntityId) WHERE ConsumedAt IS NULL`; 5 issuers had no superseding logic | `ApprovalToken.SupersededAt`; shared `PrepareForIssueAsync` supersedes prior expired tokens in the same transaction before issuing a new one | **Fixed & tested** |
| NEW-5 | Security | Manager-PIN approvals not scoped to tenant — a manager in another shop (with their own valid PIN) could approve actions in the caller's shop | All 7 manager-PIN issuers looked the manager up by email only; `Users` has no tenant query filter and email is unique only per-tenant | All 7 lookups filtered by caller's `TenantId`; 4 issuers without a tenant context given `ITenantContext`; tokens stamped with caller's tenant | **Fixed & tested, HTTP-tested** (`VAL-SEC-02` probe `ShopA_Cashier_CannotGetApprovalFrom_ShopB_Manager`) |
| NEW-6 | Authorization/Usability | DashboardController restricted to BoutiqueOwner (`RequireOwner`), causing 403 Forbidden on StoreManager/Cashier default landing, and voided sales included in dashboard summary | `DashboardController.cs` had `[Authorize(Policy = PolicyNames.RequireOwner)]`; `GetDashboardSummary_Handler` queried Invoices without filtering out voided sales | Changed policy to `PolicyNames.RequireCashier`; `GetDashboardSummary_Handler` joins Sale and filters `s.VoidedAt == null`; verified with `DashboardSummary_Tests` | **Fixed & tested** |
| NEW-7 | Correctness/Security | `DisposeStock_Handler` required a manager-approval token (Purpose `DamagedStockWriteOff`/`DamagedStockReinstatement`) for Quarantine/WriteOff/Reinstatement, but nothing in the API ever issued one — a cashier could never actually obtain one, and the handler did not verify the token's payload hash matched the request | `RequestDamagedStockToken_Command` had no issuer; `DisposeStock_Handler` checked only Purpose/ConsumedAt/ExpiresAt, not `ApprovedPayloadHash` | Added `RequestDamagedStockToken_Command/Handler` + `POST /api/damaged-stock/approval-token` (mirrors `RequestSaleVoidToken`'s pattern, tenant-scoped from the start per NEW-5); added `ApprovalPayloadHasher.ComputeDamagedStockHash`; `DisposeStock_Handler` now verifies the hash before consuming the token; updated `DisposeStock_Tests` to seed real hashes | **Fixed & tested** (`RequestDamagedStockToken_Tests.cs`, 5 tests; full suite 356/356) |
| NEW-8 | Authorization/Usability | Sidebar's entire "Reports" section (Sales/Inventory/Stock-Movement/Product/Customer) was shown to every role unconditionally, but `ReportsController` is `[Authorize(Policy = PolicyNames.RequireOwner)]` at the class level — StoreManager does not satisfy `RequireOwner` (see `Program.cs` policy registrations) | `Sidebar.tsx` had no role gate at all on these links; same class of bug as NEW-6 but on 5 links instead of 1, and never caught because the UI walkthrough was skipped | Added `isOwner` check (`BoutiqueOwner`/`SuperAdmin` only) and gated the whole Reports section plus the 4 new report screens (Margin, Tax/HSN, Customer Balances, Supplier Payables) behind it; Daily Reconciliation and Damaged Stock left ungated to match their actual backend policies (`RequireCashier` / plain `[Authorize]`) | **Fixed**; `tsc --noEmit` clean, UI-click-through pending owner's walkthrough |
| NEW-9 | Correctness | `customer-balances` CSV export was missing the `UnagedBalance` column (present in JSON and in the DTO) | Column simply omitted from `ReportsController`'s CSV `headers`/row-mapping arrays | Appended `UnagedBalance` as the last CSV column (keeps existing column positions stable for any consumer parsing by index) | **Fixed & tested build** (no dedicated CSV-column test existed either way) |
| NEW-10 | Housekeeping | Two build warnings: CS0108 (`CreditLimitsController.Request` hides `ControllerBase.Request`) and NU1903 (`Microsoft.OpenApi` 2.0.0 transitively pulled in via `Microsoft.AspNetCore.OpenApi` 10.0.x, GHSA-v5pm-xwqc-g5wc) | Action method named `Request`; no explicit `Microsoft.OpenApi` pin | Renamed action to `RequestChange` (route unaffected — it comes from `[HttpPost]`, not the method name); pinned `Microsoft.OpenApi` to 2.7.5 directly in `BoutiquePOS.API.csproj` (2.x line fix per the advisory; 3.x is a breaking change this `Microsoft.AspNetCore.OpenApi` version doesn't support) | **Fixed & tested** |
| SEC-3 | Security | Dev DB password hard-coded as a fallback connection string in 29 test files, in git history since C2 | `grep "Password=" BoutiquePOS.Tests` | Fallbacks removed (tests now throw/skip when unset); `appsettings.json` placeholder matches the `Jwt:Secret` convention. **Value remains in git history** — rotation/history rewrite is the repo owner's call, not done here | **Fixed in working tree; history rewrite open (owner decision pending)** |
| EVID-1 | Process | A reported 294/294 passing run included a test (`SettleBothReservations_TransitionsStatus_PendingThenCompleted`) that should have been impossible under the pre-fix unique index | Either that run was against a database that had drifted from the tracked migrations, or the test was added after that index, pre-fix | Resolved as a side effect of the P0-3 fix; the test now genuinely passes under the corrected schema. Root cause of the stale report not separately chased | **Resolved (superseded by fix); original discrepancy not root-caused** |

## Known limited-coverage items (not defects, disclosed gaps)
- Store-credit re-issue path in `VoidSale` — covered by `Void_StoreCreditSale_ReissuesRedeemedCredit` (passed).
- `credit_already_collected` refusal path in `VoidSale` — covered by `Void_WhenCustomerCreditHasBeenCollected_IsRefused` (passed).
- Customer purchase history hides voided sales rather than listing them marked VOID.
- Thermal receipt reprint does not print "VOID".
- `ProcessExchange` is not shift-aware (tracked under the exchange ADR, NEW-2).
- A collection reversed after its shift has closed changes a *recomputed* expected cash for that shift; the close snapshot itself is unaffected.
- First-ever `OpenShift` for a brand-new tenant racing another first open can hit the `shop_configurations` unique index (HTTP 500; retry succeeds).

See `C4_MANUAL_UI_WALKTHROUGH.md` for the authenticated screen-by-screen pass covering the "UI untested" rows above; results get folded back into this register once run.


## 25 November 2026 — Walkthrough evidence and follow-up addendum

This addendum supplements the defect statuses above using the authenticated browser walkthrough and source inspection performed on 25 November 2026. It does not change the historical automated test totals or establish overall C4 acceptance.

### Existing items — updated evidence

- **P0-5a — Cashier return limit:** A manager-approved return was exercised in the browser. This does not independently establish that the cashier return-limit exception path and its boundary conditions were validated. Retain the existing qualification.
- **P0-5b — Price override:** A manager-approved price override from ₹1,500 to ₹1,200 was exercised successfully in the browser. The resulting sale was posted as `INV/26-27/0007`. This provides UI evidence for the exercised scenario; broader validation remains outstanding.
- **P0-5c — Sale void:** `INV/26-27/0007` was successfully voided through the browser. The UI confirmed ₹1,344 cash hand-back, and database inspection verified the void audit record and stock restoration. Update the UI status from untested to **UI exercised — one scenario**. This does not establish GST-independent void behavior.
- **P0-6 — Shift/store attribution:** A Cashier shift and a separate Owner shift were opened. The first Cashier shift was closed with a simulated ₹500 count, matching expected cash. The Owner shift remains open. This is limited UI evidence, not complete shift lifecycle or ownership-authorization validation.

### Additional follow-up findings

| Finding | Observation | Required follow-up |
|---|---|---|
| P0-B — GST-independent void regression coverage | Source inspection found no explicit regression tests for voiding when active GST configuration is absent or replaced. The successful November 25 void does not test either condition. | Maintainer to add and execute both regression scenarios. Keep P0-B partially evidenced until verified. |
| Sales Report — pending return treatment | The report deducted a Pending return of ₹418.95 from net sales. | Maintainer to confirm whether pending returns should affect net sales before refund completion and document the report definition. |
| Sales Report — Payment Mode Split | The report displayed ₹3,778.95 cash. | Confirm whether this is gross cash sales or net cash retained after refunds; document the intended calculation. |
| Shift close — ownership authorization | Source review raised a potential gap in checking shift ownership during close. No cross-user close attempt was performed. | Maintainer to review authorization enforcement and add an appropriate test. Do not treat this as a confirmed exploit without verification. |

### Evidence limitations

- The ₹500 shift count was simulated, not physically counted.
- The ₹1,680 cash refund was recorded and confirmed in the application and database; physical cash handover was not independently verified.
- The older walkthrough Unknown refund was resolved to Failed through the application on 24 Nov 2026 (demo data, no physical cash; no audit row, as the resolution audit action was added on 26 Nov 2026).
- The Owner shift remains open.
- The six Section C screens remain without browser validation.
- The walkthrough does not cover all P0-A operational workflows.

These observations are follow-up evidence and review items. They do not close NEW-2 (exchange accounting), SEC-3 (credential history/rotation decision), or any other previously open C4 blocker.

## P0-C recovery and authorization evidence - 26 November 2026

- The full backend test suite passed: 397/397 at the time of this entry; after the Failed-path and audit tests were added it passed 398/398 (see C4_VALIDATION_RESULTS.md, P0-C final evidence).
- The Cashier manager/owner authorization test passed with a valid Unknown-refund resolution request. The API returned 403; the reservation remained Unknown; no resolution timestamp or refund transaction was recorded.
- The backend manager-resolution endpoint exists at `POST /api/returns/resolve-refund`.
- The manager-facing Unknown-refund resolution UI is in `frontend/boutiquepos-web/src/pages/returns/ReturnDetailPage.tsx`. The earlier search of `frontend/src` looked in the wrong folder.
- The older walkthrough Unknown refund was resolved to Failed through the application on 24 Nov 2026, not by direct database mutation. Test-seeded recovery evidence is separate from that record.

This evidence updates P0-C validation only. It does not establish C4 acceptance or remove the remaining blockers.

**Overall decision remains unchanged: C4 is not approved for closure; C5 remains blocked pending formal C4 acceptance.**

## A02-F01 / A02-F02 / A03 reconciliation addendum — 03 December 2026

This addendum is appended below the 26 November P0-C entry above without
altering it, and without altering the 24 November historical walkthrough
record referenced in that entry. It does not change the overall decision
restated immediately above, which remains in force.

**Source identity at the time of this addendum**
- Current HEAD: `d00fb9fadfa5a741454c53aea80263a41b16533e` (27 Nov 2026,
  "fix(c4): guard refund attempt ownership and recovery overlap").
- The working tree carries 15 files of **uncommitted** changes on top of
  that HEAD (+4038/-1585 lines): 6 backend production files, 7 backend
  test files, 2 frontend files — covering A02-F01, A02-F02, the A03
  exchange rewrite and its new rollback regression test, the daily
  reconciliation business-date fix, and the frontend GST-inclusive fix.
  None of this is part of HEAD; none of it has been committed.

**A02-F01 — ShiftsController HTTP 400 -> 403**
Present in the working tree. `ShiftsController.FromResult<T>` maps
`shift_close_forbidden` / `cash_movement_forbidden` to HTTP 403; every
other failure code is unchanged at 400. All five scenarios the maintainer
asked for are covered by tests in
`C4_ValSec_HttpAuthorizationAndTenantIsolation_Tests.cs`: cross-cashier
close denied with no side effects, cross-cashier cash-movement denied with
no side effects, manager can close another cashier's shift, manager can
record a cash movement on another cashier's shift, and tenant isolation
holds for manager actions. **Status: inspected and source-traced only;
not independently executed in this engagement** (this reviewing
environment has no `dotnet` or PostgreSQL access).

**A02-F02 — atomic audit persistence**
Present in the working tree. `CloseShift_Handler` and
`RecordCashMovement_Handler` now call `AuditLogService.LogInTransaction`
before `SaveChangesAsync`, replacing the prior post-commit `LogAsync`
call the maintainer flagged as able to suppress persistence failures. A
`SaveChangesInterceptor`-based failure test in `CloseShift_Tests.cs` and
`RecordCashMovement_Tests.cs` forces the audit insert to fail and confirms
the entire financial operation rolls back with it; a paired success-path
test confirms the persisted audit row carries the correct actor and
entity details. **Status: inspected and source-traced only; not
independently executed in this engagement.**

**A03 — exchange accounting, atomic rollback gap**
The exchange handler (`ProcessExchange_Handler.cs`) is implemented, not a
design doc only. Its one previously open gap — covering a failure that
occurs after the return leg has been fully processed in memory but before
the replacement sale's stock decrement commits — is now covered by a new
test, `Concurrent_TwoExchanges_OneUnitReplacementStock_LoserRollsBackReturnLegEntirely`,
added to `ProcessExchange_SettlementTests.cs`. It races two independent
exchanges for one unit of replacement stock on two separate connections,
relying on PostgreSQL's own row-level locking to resolve the race, and
asserts the losing exchange leaves no return, reservation, exchange, or
replacement-sale record behind. **Status: LOCALLY EXECUTED by the repo
owner against `boutiquepos_c1` — 1 total, 1 passed, 0 failed, 0 skipped,
14.2 seconds, build succeeded with 16 warnings.** This is the only item in
this addendum confirmed by an actual local test run; A02-F01, A02-F02, and
the rest of A03 above were inspected and source-traced only.

**P0-C synthetic manager-UI evidence**
No new P0-C work in this addendum. The evidence the maintainer asked for
(UI outcome, reservation state, persisted audit action, absence of a
refund transaction) is the existing "P0-C final evidence (26 Nov 2026,
update)" section above and in `C4_VALIDATION_RESULTS.md` — reused as-is,
not regenerated, per the maintainer's own "no need to execute another
synthetic resolution unnecessarily." The 24 November historical record
remains exactly as written above.

**Repomix snapshot discrepancy (disclosed, not resolved)**
The maintainer's review cites `C4_2026-11-30_P0C_A02_repomix.xml` (945
files) as the snapshot reviewed. No file by that name exists anywhere in
this repository's git history or current working tree. The nearest file
present is the untracked `C4_2026-12-02_A02-validation_repomix.xml` (944
files by exact count) — a different filename and date. A new snapshot,
`C4_2026-12-03_A02-A03-handover_repomix.xml` (949 files, 8,869,570 bytes,
SHA-256 `d8a8c706ce68112aa9a8f808b45e71aa87a4b4ad02e9dd535b7e7ee5dcd39b8e`),
was generated 03 Dec 2026 from the current working tree (HEAD plus the
uncommitted changes above). This filename/count discrepancy is reported
for the repo owner/maintainer to reconcile; it has not been resolved or
guessed at here.

This addendum does not claim maintainer acceptance or C4 closure. The
decision stated above — C4 not approved for closure, C5 blocked — remains
unchanged.
