# ADR 005 - C4 Phase E: Shifts, Cash Close, Business Day, Variance, and Reopen

**Status:** Proposed
**Date:** 2026-11-16
**Phase:** C4 Phase E
**Supersedes:** none
**Related:** ADR 004 (Customer Credit, Store Credit, Collections), ADR 003 (Supplier Bills, 3-Way Match, APLedger), ADR 002 (Refund Reservation Model), DEC-06 (permissions/limits), DEC-08 (business day and close policy), DEC-09 (rounding and precision), DEC-10 (costing), GitHub #5 Section 6 (owner decisions), C4 Phase D Closure Section 7 (Phase E handoff), C4 Phase C/D Closure Section 7 (tooling constraints)

---

## 1. Context and scope

### 1.1 Phase E position in C4

C4 is a cross-cutting milestone closing gaps in costing, refunds, credit, cash, and reporting across app Phases 0-10. It has eight sub-workstreams A-H. Phases A, B, C, D are complete (~65% of C4 by remaining work). Phase E is the cash-operations workstream: named shift open/close, cash movements (float/paid-in/paid-out), counted-vs-expected variance, the 04:00 business-day boundary, controlled reopen, and a daily reconciliation surface that ties Phase D's receivable/store-credit/collection ledgers to the day's cash.

Phase E is on the critical path for the back half of C4. Phase F (reports, exports) is blocked on E because report definitions must be built on top of the reconciliation surface E establishes (FD-09). Phase G (full golden-day fixture) is blocked on E/F. Phase H (review, corrections, closure) follows G. So E is the last greenfield data-model workstream before reporting.

### 1.2 Owner decisions locked in GitHub #5 Sections 5 and 6

These decisions are locked and not open for ADR debate. They are reproduced here as the authoritative input for Phase E.

DEC-06 (permissions, limits, approvals):

1. Cashier discount up to 10% combined effective without manager approval; above 10% requires approval.
2. Manual selling-price override requires manager approval.
3. Cashier return value up to INR 1,000 per return; above requires approval.
4. Cash variance at closing: cashier may record up to INR 100 variance with mandatory reason; above INR 100 requires manager approval.
5. Owner operating alone may approve own exceptions through re-authentication and recorded reason.
6. Approval validity is 60 seconds, single-use, bound to the exact approved transaction payload.
7. Posted transaction void/correction requires manager authorization, recorded reason, auditable reversal.
8. Cashier recording a cash variance does not eliminate that variance; preserve both counted and expected amounts in closing records.
9. These are initial per-shop configurable defaults, not permanent hard-coded constraints; do not introduce a generalized rules engine.

DEC-08 (business day and close):

1. Shop timezone is Asia/Kolkata by default; configurable per shop.
2. Business-day cutoff is 04:00 local time by default; owner-configurable.
3. Business day is defined by the configured cutoff, not midnight or UI logout.
4. Cashier shift requires explicit open and explicit close.
5. At cutoff, if a shift is open: do not close automatically, do not lose transactions; warn and preserve correct business-day and shift attribution.
6. Backdating posted transactions is not allowed.
7. Late corrections are new correction/reversal entries linked to original documents.
8. Closed-day history must not be silently edited.
9. Reopen or correct of a closed shift or day requires manager/owner approval, re-authentication and recorded reason.
10. Reporting must clearly distinguish transaction date, business date and correction date.

### 1.3 What discovery found - the six answers

Discovery was performed against branch `phase-c4-costing` at HEAD `708819c`, working tree clean, database `boutiquepos_c1`, all migrations applied, 194/194 tests passing.

**Q1 - Existing shift/cash/business-day code.** None. A recursive filename search for `Shift|CashMovement|CashCount|Cashier|BusinessDay|Reconcil|CloseShift|OpenShift|PaidIn|PaidOut|Float` across `backend/BoutiquePOS.*` returned exactly one file: `Features/PurchaseOrders/Reconciliation/PurchaseOrder_Reconciliation_Handler.cs` - which is purchase-order reconciliation, not shift or cash reconciliation. Phase E is entirely greenfield at the entity, handler, controller, and migration layers.

**Q2 - Existing shop settings or generic configuration entity.** None generic. Two specific per-scope config entities exist and are the house pattern:

- `GstConfiguration` (Entities/Tax/) - one row per tenant, with `GetGstConfig_Handler`, `SetupGstConfig_Handler`, `GstConfigController`.
- `LowStockConfiguration` (Entities/Inventory/) - per-variant threshold, with `GetLowStockConfig_Handler`, `SetLowStockConfig_Handler`, `LowStockConfigController`.

No `ShopSettings`, `StoreSettings`, or generic settings table exists. Phase E must add a per-tenant configuration entity for business-day cutoff, timezone, and cash-variance limit; the `GstConfiguration` pattern is the template.

**Q3 - Approval infrastructure.** The `ApprovalToken` entity and `ApprovalPurpose` enum already exist and are directly reusable for Phase E. `ApprovalToken` is `TenantAwareEntity`-derived, carries `CashierUserId`, `ManagerUserId`, `Purpose`, `IssuedAt`, `ExpiresAt`, `ConsumedAt`, `ReferenceEntityType`, `ReferenceEntityId`, and `ApprovedPayloadHash` (SHA-256 over "Purpose|canonical(payload)"). Consumption is transaction-bound (idempotent-safe across rollback). Current `ApprovalPurpose` values are: `SaleDiscount`, `BillDiscrepancy`, `PurchaseReturn`, `DamagedStockWriteOff`, `DamagedStockReinstatement`, `Void`, `Reversal`, `Adjustment`, `CreditLimitChange`, `CollectionReversal`, `CreditLimitException` (11 values). Phase E adds two: `ShiftReopen`, `CashVarianceException`. Both follow the append-only addition pattern; no reordering.

**Q4 - Ledger sources Phase E aggregates.** Phase D's closure doc Section 7 names the exact sources Phase E inherits:

- `CustomerLedger` - credit-sales-today (filter by `PostedAt`, `ReferenceType = "Sale"`) and exposure-derivation.
- `StoreCreditLedger` - store-credit-redemptions-today (filter by `ReferenceType = "Redemption"`).
- `CustomerCollection` - collections-today (filter by `CollectedAt`) with `CollectionMode` distinguishing cash vs UPI vs card.
- `CustomerCollection` where `ReversedAt` is today - reversals-today.
- `ApprovalToken` rows where `ConsumedAt` is today - approvals-consumed-today.

Discovery also confirmed the existing `DbSet` surface supports these reads without new joins: `CustomerLedgers`, `StoreCreditLedgers`, `StoreCreditAccounts`, `CustomerCollections`, `CustomerCollectionAllocations`, `SupplierLedgers`, `SupplierPayments`, `InventoryLedger`, `Sales`, `SaleItems`, `Payments`, `PaymentSplits`, `SaleReturns`, `SaleReturnItems`, `RefundTransactions`, `ExchangeTransactions`, `ApprovalTokens`.

**Q5 - Tender model at sale time.** `PaymentSplit` carries `PaymentMode` as an enum (integer ordinal), and `payment_splits` exists as a snake_case table. There is no `PaymentMode.Credit` (ADR 004 D10). Store-credit splits, if any ever post, would carry `PaymentMode.StoreCredit`. Phase E's reconciliation must read `PaymentSplit` to compute cash tender for the day, filtering on `PaymentMode.Cash`. This is a plain read; no schema change.

**Q6 - Naming convention.** ADR 004 Section 1.4 Seam 4 documents the split: legacy tables (Phase 0 through Phase 5 Returns) are PascalCase; modern tables (Phase B onward) are snake_case with explicit `ToTable(...)` overrides. Phase E tables follow the snake_case convention: `shifts`, `cash_movements`, `shift_closes`, `shop_configurations`. New enum values are appended, never reordered.

### 1.4 The two structural seams Phase E must close or document

**Seam 1 - No business-day attribution on existing posted operations.** `Sale`, `Payment`, `SaleReturn`, `RefundTransaction`, `CustomerCollection`, `CustomerLedger`, `StoreCreditLedger` all carry `PostedAt` or equivalent timestamps but no `BusinessDate`. Today, "which business day did this transaction belong to?" can only be derived by applying the current cutoff retrospectively - and if the cutoff is later changed, historical attribution would shift. Phase E must decide whether to (a) derive business date on the fly in reports (accepting that cutoff changes reinterpret history) or (b) stamp a `BusinessDate` on each new posted operation going forward (preserving historical attribution) while leaving legacy rows attributed by current cutoff. **Phase E chooses (b) for Phase E-era operations and leaves legacy to Phase F.** A new nullable `BusinessDate` column on `Shift` and `CashMovement` carries the attribution Phase E actually needs; a broader backfill across prior-phase documents is out of scope (documented as a limitation).

**Seam 2 - Reconciliation surface does not yet exist.** There is no entity, handler, or endpoint that answers "for business day D and store S, what were the totals?" Phase E establishes this surface as a read-only handler (`GetDailyReconciliation_Handler`) that aggregates the ledgers and posted documents named in Q4. Phase F will build reports on top of this surface; the surface itself must therefore be complete enough that FD-09 report definitions can be expressed from it without Phase F adding new aggregation logic. The ADR commits to a defined set of reconciliation lines (Section 2, D7) and no more; additions are a Phase F change requiring an amendment.

### 1.5 No backfill required

Discovery confirmed no `Shift`, `CashMovement`, or `ShiftClose` rows exist (the tables do not exist). Therefore Phase E has no historical close records to reconstruct and no pre-existing "closed day" to reconcile against. The first shift opened under Phase E starts the history. Legacy daily totals - for days before Phase E shipped - are reportable by Phase F from posted operations but will not carry shift-close or counted-cash information, because that information was never captured. This is a documented limitation (Section 7), not a backfill task.

### 1.6 Scope and non-scope

In scope:

- `ShopConfiguration` entity (business-day cutoff, timezone, cash-variance limit), with get/set handlers and controller.
- `Shift` entity with `Open` and `Closed` states, `OpenedAt`, `ClosedAt`, `OpenedByUserId`, `ClosedByUserId`, `OpeningFloat`, `BusinessDate`.
- `CashMovement` entity for manual movements (opening-float is captured on `Shift.OpeningFloat`; manual paid-in/paid-out are `CashMovement` rows).
- `ShiftClose` entity, versioned (each close is a new row; reopen supersedes but does not delete).
- Handlers: `OpenShift`, `RecordCashMovement`, `CloseShift`, `ReopenShift`, `GetShift`, `ListShifts`, `GetDailyReconciliation`, `GetShopConfig`, `SetupShopConfig`, `RequestShiftReopenToken`, `RequestCashVarianceToken`.
- Controllers: `ShiftsController`, `ReconciliationController`, `ShopConfigController`.
- Two new `ApprovalPurpose` values: `ShiftReopen`, `CashVarianceException`.
- Two new enums: `ShiftStatus`, `CashMovementType`, `CashMovementReason`, `CashMovementDirection`, `ShiftCloseStatus`.
- One migration adding the four snake_case tables, indexes, and the two `ApprovalPurpose` additions (enum-value additions do not require schema changes if the column is `integer`; the migration adds no column change for the enum).
- Unit and integration tests covering open/close/reopen lifecycle, variance thresholds, cutoff boundary, token consumption, concurrency, and reconciliation against a synthetic fixture.

Out of scope (deferred or excluded):

- Report definitions, exports, formula-injection protection (Phase F).
- Golden-day end-to-end fixture (Phase G).
- Business-day backfill of legacy documents (documented limitation, no task).
- Store-credit expiry sweep (ADR 004 D12 deferred this; Phase E does not add it; remains a deferred limitation).
- Auto-close at cutoff (explicitly forbidden by DEC-08 item 5; not a deferral, a permanent non-feature).
- Generalized rules engine for thresholds (DEC-06 item 9; not a deferral, a permanent non-feature).
- Live payment gateway or provider settlement (Day-1 is operator-recorded; excluded by the maintainer's authorization).
- Shift handover between cashiers (multiple concurrent shifts are allowed; handover between two cashiers on the same physical drawer is not modeled).

---

## 2. Decisions

### D1 - Shift scope: per-(tenant, store, cashier)

A shift is bound to one tenant, one store, and one cashier. Multiple shifts may be open concurrently in the same store (one per active cashier); at most one shift may be open per (tenant, store, cashier) at any time. This is enforced by a partial unique index on `(tenant_id, store_id, cashier_user_id) WHERE status = 'Open'`.

Rationale: DEC-08 item 4 requires explicit open and close per cashier, DEC-06 item 4 binds cash variance to a cashier, and the maintainer's language throughout GitHub #5 references "cashier handover" and "named cash opening". A per-store or per-drawer model would put two cashiers' variances into one close record and violate the asymmetric-verification principle. The cost is that a single physical drawer shared by two cashiers (a real small-shop pattern) is modeled as two shifts whose expected-cash lines overlap; reconciliation must therefore not assume that "store cash" is the union of "open shifts' cash". Documented in Section 5.5 and Section 7.

### D2 - Business-day attribution: derived at open, stamped on movement, not retroactive

`Shift.BusinessDate` is set at open time to the business date that contains `OpenedAt`, using the current `ShopConfiguration.BusinessDayCutoffLocal`. Each `CashMovement` also carries its own `BusinessDate`, derived the same way at insert time. A shift that spans the cutoff (e.g. opened at 02:00 on 2026-11-17 IST, still open at 04:00) is attributed: its opening float and any movement before 04:00 carry `BusinessDate = 2026-11-16`; movements after 04:00 carry `BusinessDate = 2026-11-17`; the shift itself carries the `BusinessDate` of its open. `ShiftClose` records the set of business dates the shift touched, so the close can be reported against each. This is DEC-08 items 5 and 10: cutoff does not force-close, attribution is preserved, business date is distinguishable from transaction date.

Cutoff changes do not reinterpret history: a `Shift` opened under cutoff 04:00 retains its stamped `BusinessDate` even if the shop later changes the cutoff to 02:00. This is a deliberate choice; the alternative (retroactive reinterpretation) would violate "closed-day history must not be silently edited" in effect even if not in letter. Reports in Phase F must document that pre-change and post-change business dates are not directly comparable across the cutoff change; Phase E's contribution is to make that fact visible in the data model.

### D3 - Store-credit redemption is a liability movement, not cash tender

Per Section 7 of the Phase D closure doc and confirmed by the golden-day fixture arithmetic (cash 466 = float 500 + cash sale 154 - refund 118 + collection 30, with no store-credit term), a store-credit redemption does not contribute to expected cash. `GetDailyReconciliation_Handler` surfaces store-credit redemption as a separate line (`StoreCreditRedeemed`) so operators can see it, but the expected-cash calculation excludes it.

This is also correct financially: a store-credit redemption extinguishes a liability (the shop owed the customer store credit; now it does not) without moving cash. Treating it as tender would overstate the drawer.

### D4 - Collection of old dues counts as today's cash, surfaced distinctly

Per Section 7 of the Phase D closure doc and confirmed by the golden-day fixture (old due 30 collected in cash contributes to cash 466), a collection of an outstanding customer due in cash counts as today's cash. `GetDailyReconciliation_Handler` surfaces it as a distinct `CollectionCash` line so that operators can see "cash from sales today" separately from "cash from old dues today". Both are cash; both are in expected cash; they are not the same line.

`CustomerCollection.CollectionMode` (Cash, UPI, Card) determines whether the collection contributes to cash reconciliation. Non-cash collections are surfaced in the reconciliation as `CollectionNonCash` and do not enter expected cash.

### D5 - Business-day cutoff at 04:00 local default, configurable per shop

The cutoff is stored as `ShopConfiguration.BusinessDayCutoffLocal` (a `TimeSpan`, default `04:00:00`) and `ShopConfiguration.TimezoneId` (a string IANA identifier, default `"Asia/Kolkata"`). The business date for a timestamp is computed as:

    local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz)
    adjusted = local - cutoff
    businessDate = DateOnly.FromDateTime(adjusted)

This is a single function, implemented in the Domain layer as `BusinessDayResolver.GetBusinessDate(DateTime utc, ShopConfiguration config)`, and used by both `OpenShift_Handler` and `RecordCashMovement_Handler` to stamp `BusinessDate`. No handler computes its own business date; a code-review rule and a test assert this.

The cutoff is per-shop, not per-store, because DEC-06 item 9 and DEC-08 item 2 describe shop-level configurability; multi-store-per-tenant is not a Day-1 feature. If per-store cutoffs are ever needed, the `ShopConfiguration` row is keyed by tenant and the field can later become a per-store override; no schema change would be needed because a new `store_configurations` table could layer on top.

### D6 - Variance is recorded, never cleared; counted and expected are separate fields

Per DEC-06 item 8, cash variance does not eliminate the variance. `ShiftClose` stores `ExpectedCash`, `CountedCash`, and `Variance = CountedCash - ExpectedCash` as three separate columns. Recording the variance closes the shift; it does not zero out the difference. The reconciliation surface surfaces variance as its own line; the close report shows both expected and counted; a variance of zero is still shown as a recorded observation (counted = expected = variance 0), not as the absence of a record.

Threshold: `|Variance| <= ShopConfiguration.CashierCashVarianceLimit` (default INR 100.00) permits a cashier to record variance with mandatory `VarianceReason`. Above the threshold requires a `CashVarianceException` approval token bound to the exact `(shiftId, expectedCash, countedCash, variance, varianceReason)` payload. The token is consumed in the same transaction as the close. Owner-alone self-approval follows DEC-06 item 5: re-authentication (the existing PIN verification path) plus recorded reason, and the token is still issued and consumed (no bypass of the token path; the token just has `CashierUserId == ManagerUserId`).

### D7 - Reopen is versioned close, never edit

Per DEC-08 items 8 and 9, closed-day history is not silently edited; reopen requires manager/owner approval, re-authentication, recorded reason. `ShiftClose` is therefore a versioned record: the original close is row `C1`. A reopen transitions the `Shift` from `Closed` back to `Open` and does not touch `C1`. The subsequent re-close writes row `C2` with `SupersedesCloseId = C1`. The `Shift.CurrentCloseId` pointer advances to `C2`. Both `C1` and `C2` are preserved. The reopen itself is recorded on the `Shift` (`ReopenedAt`, `ReopenedByUserId`, `ReopenReason`, `ReopenApprovalTokenId`), not on a close row, because a reopen is a property of the shift's state history, not of a close record.

Reopen requires a `ShiftReopen` approval token bound to the exact `(shiftId, reason)` payload. Reopen does not edit any posted financial document; it only allows the shift to accrue more movements and to be re-closed. A reopen of a close whose `ExpectedCash` included sale cash from a now-corrected sale is not an edit path; the correction is a separate reversal (Phase D pattern), and the re-close reflects the post-reversal ledger state. This is deliberate: reopen fixes the close record, reversal fixes the underlying postings.

### D8 - Cash-movement types: manual movements only; sale/refund/collection cash is derived

`CashMovement` stores only manual movements: opening-float is on `Shift.OpeningFloat`; `PaidIn` and `PaidOut` are `CashMovement` rows. Cash from sales, refunds, collections, and supplier payments is **derived at reconciliation time** from `PaymentSplit` (where `PaymentMode = Cash` and the payment is in the shift's business-date range), `RefundTransaction` (where `RefundMode = Cash`), `CustomerCollection` (where `CollectionMode = Cash`), and `SupplierPayment` (where `PaymentMode = Cash`). Deriving these avoids a second source of truth that could drift; the ledger is authoritative, the reconciliation is a read.

`CashMovement` carries a `CashMovementReason` enum: `FloatAdjustment`, `MiscDeposit`, `MiscWithdrawal`, `SupplierPayment`, `PettyExpense`, `Other`. For `Other`, `Reason` is required. `CashMovementType` distinguishes `PaidIn` from `PaidOut` at the structural level (not just sign), so a downstream report cannot flip the sign by accident.

### D9 - Shop configuration lives in a new ShopConfiguration entity

`ShopConfiguration` is a `TenantAwareEntity` with one row per tenant, following the `GstConfiguration` pattern exactly. Fields: `BusinessDayCutoffLocal` (`TimeSpan`, default `04:00:00`), `TimezoneId` (`string`, default `"Asia/Kolkata"`), `CashierCashVarianceLimit` (`decimal(18,2)`, default `100.00`). Handlers `GetShopConfig_Handler` and `SetupShopConfig_Handler` mirror `GetGstConfig_Handler` and `SetupGstConfig_Handler`. `ShopConfigController` mirrors `GstConfigController`.

Lazy default: if no `ShopConfiguration` row exists for the tenant, the getter returns the defaults and the setter creates the row. This avoids requiring an explicit setup step before the first shift can open; the maintainer's "Install -> Configure Shop -> ..." journey in GitHub #5 is served by the setter and by the defaults, and no workflow is blocked waiting for a config row.

### D10 - Handlers, controllers, and endpoint paths follow observed conventions

Handlers follow the `Xxx_Handler.cs` naming observed in the repo (`OpenShift_Handler`, `CloseShift_Handler`, `ReopenShift_Handler`, `RecordCashMovement_Handler`, `GetShift_Handler`, `ListShifts_Handler`, `GetDailyReconciliation_Handler`, `GetShopConfig_Handler`, `SetupShopConfig_Handler`, `RequestShiftReopenToken_Handler`, `RequestCashVarianceToken_Handler`). Commands and queries follow `Xxx_Command` / `Xxx_Query`. Controllers are `ShiftsController` (routes under `/api/shifts`), `ReconciliationController` (`/api/reconciliation`), `ShopConfigController` (`/api/shop-config`). Exact route shapes are recorded in Section 4; they mirror the observed `CustomersController`, `GstConfigController`, and the Phase D collection endpoints.

The two new approval-token request handlers (`RequestShiftReopenToken_Handler`, `RequestCashVarianceToken_Handler`) reuse the existing `VerifyManagerPin` path. They do not add a new PIN mechanism; they add two new `ApprovalPurpose` values and two canonical payload builders (Section 4).

---

## 3. Schema sketch

### 3.1 New entities

**ShopConfiguration** (table `shop_configurations`, snake_case):

- `Id` (`uniqueidentifier`, PK)
- `TenantId` (`uniqueidentifier`, FK -> tenants, required)
- `BusinessDayCutoffLocal` (`time`, default `04:00:00`)
- `TimezoneId` (`nvarchar(64)`, default `Asia/Kolkata`)
- `CashierCashVarianceLimit` (`decimal(18,2)`, default `100.00`)
- `Id`, `CreatedAt`, `UpdatedAt` (from `BaseEntity` base); `TenantId` (from `TenantAwareEntity` base)
- Unique index on `TenantId` (one row per tenant)

**Shift** (table `shifts`, snake_case):

- `Id` (`uniqueidentifier`, PK)
- `TenantId` (`uniqueidentifier`, FK -> tenants, required)
- `StoreId` (`uniqueidentifier`, required; store is a logical concept today - the repo has `Tenant` but no `Store` entity; see Section 7 limitation. For Day 1, `StoreId` is populated with the tenant's default store id, or with `TenantId` if no store concept is introduced.)
- `CashierUserId` (`uniqueidentifier`, FK -> users, required)
- `OpenedAt` (`datetime2(3)`, required)
- `OpenedByUserId` (`uniqueidentifier`, FK -> users, required)
- `OpeningFloat` (`decimal(18,2)`, required, >= 0)
- `BusinessDate` (`date`, required; stamped at open per D2)
- `Status` (`int`, enum `ShiftStatus`: `Open = 0`, `Closed = 1`; required)
- `ClosedAt` (`datetime2(3)`, nullable)
- `ClosedByUserId` (`uniqueidentifier`, nullable)
- `CurrentCloseId` (`uniqueidentifier`, nullable; points to latest `ShiftClose`; null while open and before first close)
- `ReopenedAt` (`datetime2(3)`, nullable)
- `ReopenedByUserId` (`uniqueidentifier`, nullable)
- `ReopenReason` (`nvarchar(500)`, nullable)
- `ReopenApprovalTokenId` (`uniqueidentifier`, nullable; FK -> `approval_tokens`)
- `Id`, `CreatedAt`, `UpdatedAt` (from `BaseEntity` base); `TenantId` (from `TenantAwareEntity` base)
- Unique partial index on `(TenantId, StoreId, CashierUserId) WHERE Status = 'Open'` (enforces D1)
- Index on `(TenantId, BusinessDate, StoreId)` (list-by-day)

**CashMovement** (table `cash_movements`, snake_case):

- `Id` (`uniqueidentifier`, PK)
- `TenantId` (`uniqueidentifier`, FK -> tenants, required)
- `ShiftId` (`uniqueidentifier`, FK -> shifts, required)
- `Type` (`int`, enum `CashMovementType`: `PaidIn = 0`, `PaidOut = 1`)
- `Reason` (`int`, enum `CashMovementReason`: `FloatAdjustment = 0`, `MiscDeposit = 1`, `MiscWithdrawal = 2`, `SupplierPayment = 3`, `PettyExpense = 4`, `Other = 5`)
- `Amount` (`decimal(18,2)`, required, > 0)
- `ReasonDetail` (`nvarchar(500)`, nullable; required when `Reason = Other`, enforced in handler + validator)
- `BusinessDate` (`date`, required; stamped at insert per D2)
- `OccurredAt` (`datetime2(3)`, required)
- `RecordedByUserId` (`uniqueidentifier`, FK -> users, required)
- `Id`, `CreatedAt`, `UpdatedAt` (from `BaseEntity` base); `TenantId` (from `TenantAwareEntity` base)
- Index on `(TenantId, ShiftId, OccurredAt)`
- Index on `(TenantId, BusinessDate)`

**ShiftClose** (table `shift_closes`, snake_case):

- `Id` (`uniqueidentifier`, PK)
- `TenantId` (`uniqueidentifier`, FK -> tenants, required)
- `ShiftId` (`uniqueidentifier`, FK -> shifts, required)
- `Version` (`int`, required; 1, 2, 3, ... per shift)
- `ExpectedCash` (`decimal(18,2)`, required)
- `CountedCash` (`decimal(18,2)`, required)
- `Variance` (`decimal(18,2)`, required; computed = `CountedCash - ExpectedCash`; stored for query speed, asserted equal in handler)
- `VarianceReason` (`nvarchar(500)`, nullable; required when `Variance <> 0`)
- `VarianceApprovalTokenId` (`uniqueidentifier`, nullable; FK -> `approval_tokens`; required when `|Variance| > CashierCashVarianceLimit`)
- `BusinessDatesTouched` (`nvarchar(200)`, required; comma-separated ISO dates, e.g. `2026-11-16,2026-11-17`; documents D2's cutoff-spanning attribution)
- `ClosedAt` (`datetime2(3)`, required)
- `ClosedByUserId` (`uniqueidentifier`, FK -> users, required)
- `SupersedesCloseId` (`uniqueidentifier`, nullable; FK -> `shift_closes`; set on re-close, null on first close)
- `Id`, `CreatedAt`, `UpdatedAt` (from `BaseEntity` base); `TenantId` (from `TenantAwareEntity` base)
- Unique index on `(ShiftId, Version)`
- Index on `(TenantId, ClosedAt)`

### 3.2 Modified entities

None. Phase E does not add columns to any prior-phase table. Business-date attribution on prior-phase documents is not backfilled and not stamped (Section 1.4 Seam 1, Section 7).

### 3.3 New enum values

`ApprovalPurpose` gains two values, appended:

- `ShiftReopen = 11`
- `CashVarianceException = 12`

`CashMovementReason` and the other Phase E enums are new enums, not extensions.

### 3.4 Indexes and constraints

- Partial unique index `uq_shifts_open_per_cashier` on `shifts(TenantId, StoreId, CashierUserId) WHERE Status = 0` enforces D1.
- Unique index `uq_shop_configurations_tenant` on `shop_configurations(TenantId)` enforces D9's one-row-per-tenant.
- Unique index `uq_shift_closes_shift_version` on `shift_closes(ShiftId, Version)` enforces D7's versioning.
- FK `fk_shift_closes_supersedes` on `shift_closes(SupersedesCloseId) REFERENCES shift_closes(Id)` self-reference, nullable.
- FKs to `approval_tokens` from `shifts(ReopenApprovalTokenId)` and `shift_closes(VarianceApprovalTokenId)`, nullable; both set at close/reopen in the same transaction as token consumption.
- Check constraint `ck_shift_closes_variance` asserting `Variance = CountedCash - ExpectedCash` (defensive; handler also asserts).
- Check constraint `ck_cash_movements_amount_positive` asserting `Amount > 0`.
- Check constraint `ck_cash_movements_other_reason` asserting `(Reason <> 5) OR (ReasonDetail IS NOT NULL AND LEN(ReasonDetail) > 0)`.

### 3.5 Migration sequence

A single additive migration `PhaseE_Shifts_CashClose_BusinessDay`:

1. `CreateTable("shop_configurations", ...)` + unique index.
2. `CreateTable("shifts", ...)` + partial unique index + indexes + FKs.
3. `CreateTable("cash_movements", ...)` + indexes + FKs.
4. `CreateTable("shift_closes", ...)` + unique index + FK to `shifts` + self-FK + FKs to `approval_tokens` + check constraints.
5. No data backfill.

The enum additions do not appear in the migration because `ApprovalPurpose` is stored as `int` and new integer values need no column change. They are a code-only change; a `dotnet build` after the enum addition and before the migration ensures the enum compiles.

No `DropTable`, no `DropColumn`, no `AlterColumn` on populated tables. The migration is purely additive and can be trusted from EF generation after inspection per C4 Phase C/D Closure Section 7 tooling constraints; a clone-and-rehearse step on `boutiquepos_c1_clone` runs before applying to `boutiquepos_c1`.

---

## 4. Handler inventory

Handler and command/query files follow the observed `Xxx_Handler.cs`, `Xxx_Command.cs`, `Xxx_Query.cs` naming. Validators follow the observed `Xxx_Validator.cs`. Controllers are listed at the end.

### 4.1 OpenShift

- Files: `Features/Shifts/Open/OpenShift_Command.cs`, `OpenShift_Handler.cs`, `OpenShift_Validator.cs`, `OpenShift_Response.cs`; `Controllers/ShiftsController.cs`.
- Input: `CashierUserId` (defaults to `ICurrentUserContext.UserId`), `OpeningFloat`, optional `BusinessDateOverride` (only permitted for the current business day; backdating forbidden per DEC-08 item 6 and enforced by validator).
- Behaviour: resolve business date via `BusinessDayResolver.GetBusinessDate(DateTime.UtcNow, shopConfig)`; insert `Shift` with `Status = Open`; wrap in a transaction; catch the partial-unique-index violation and return a typed `ShiftAlreadyOpen` error.
- Output: `ShiftId`, `OpenedAt`, `BusinessDate`, `OpeningFloat`, `Status`.
- Emits audit log entry via `IAuditLogService.LogAsync` (existing service; observed in test setup per handoff).

### 4.2 RecordCashMovement

- Files: `Features/Shifts/RecordCashMovement/...`.
- Input: `ShiftId`, `Type`, `Reason`, `Amount`, `ReasonDetail`, optional `OccurredAt` (defaults to `DateTime.UtcNow`; cannot be in the future; cannot be before `Shift.OpenedAt`; cannot be on a business day earlier than the shift's `BusinessDate`).
- Behaviour: load shift `FOR UPDATE`; assert `Status = Open`; assert `Amount > 0`; assert `ReasonDetail` when `Reason = Other`; stamp `BusinessDate` per D2; insert; update `Shift.UpdatedAt`.
- Output: `CashMovementId`, `BusinessDate`.

### 4.3 CloseShift

- Files: `Features/Shifts/Close/...`.
- Input: `ShiftId`, `CountedCash`, optional `VarianceReason`, optional `VarianceApprovalTokenId`.
- Behaviour:
  - Load shift `FOR UPDATE`; assert `Status = Open`.
  - Compute `ExpectedCash` via `IDailyReconciliationService.ComputeExpectedCashAsync(shiftId, ct)` (Section 4.7).
  - Compute `Variance = CountedCash - ExpectedCash`.
  - If `Variance <> 0`, assert `VarianceReason` non-empty.
  - If `|Variance| > shopConfig.CashierCashVarianceLimit`, assert `VarianceApprovalTokenId` non-null; load token `FOR UPDATE`; assert `Purpose = CashVarianceException`, `ConsumedAt IS NULL`, `ExpiresAt > UtcNow`, `ApprovedPayloadHash == Hash("CashVarianceException|" + canonical(shiftId, expectedCash, countedCash, variance, varianceReason))`.
  - Insert `ShiftClose` with `Version = COALESCE(MAX(Version), 0) + 1`, `SupersedesCloseId = Shift.CurrentCloseId`.
  - Set `Shift.CurrentCloseId = newClose.Id`, `Shift.Status = Closed`, `Shift.ClosedAt`, `Shift.ClosedByUserId`.
  - Consume token (`ConsumedAt = UtcNow`, `ReferenceEntityType = "ShiftClose"`, `ReferenceEntityId = newClose.Id`).
  - All in one transaction.
- Output: `ShiftCloseId`, `Version`, `ExpectedCash`, `CountedCash`, `Variance`, `BusinessDatesTouched`.

### 4.4 ReopenShift

- Files: `Features/Shifts/Reopen/...`.
- Input: `ShiftId`, `Reason`, `ReopenApprovalTokenId`.
- Behaviour:
  - Load shift `FOR UPDATE`; assert `Status = Closed`.
  - Load token `FOR UPDATE`; assert `Purpose = ShiftReopen`, `ConsumedAt IS NULL`, `ExpiresAt > UtcNow`, `ApprovedPayloadHash == Hash("ShiftReopen|" + canonical(shiftId, reason))`.
  - Set `Shift.Status = Open`, `Shift.ReopenedAt = UtcNow`, `Shift.ReopenedByUserId`, `Shift.ReopenReason`, `Shift.ReopenApprovalTokenId`, `Shift.ClosedAt = NULL`, `Shift.ClosedByUserId = NULL`. Do not touch `Shift.CurrentCloseId`; it still points to the superseded close, which is preserved.
  - Consume token.
  - All in one transaction.
- Output: `ShiftId`, `Status = Open`, `ReopenedAt`.

### 4.5 GetShift

- Files: `Features/Shifts/Get/...`.
- Input: `ShiftId`.
- Output: full shift projection including `CurrentClose` (nullable), all `CashMovements` for the shift, and a derived `ExpectedCash` (for open shifts) or the stored `ShiftClose` (for closed shifts).

### 4.6 ListShifts

- Files: `Features/Shifts/List/...`.
- Input: `BusinessDate` (optional), `StoreId` (optional), `CashierUserId` (optional), `Status` (optional), `Page`, `PageSize`.
- Output: paginated list projection.
- Read authorization: cashier sees own shifts only; manager/owner sees all shifts in tenant.

### 4.7 GetDailyReconciliation

- Files: `Features/Reconciliation/Daily/...`; `Controllers/ReconciliationController.cs`.
- Input: `BusinessDate`, `StoreId`.
- Output: a `DailyReconciliation` object with named lines. Each line carries `(Name, Amount, Source, Notes)`. Lines:
  - `OpeningFloat` = sum of `Shift.OpeningFloat` for shifts whose `BusinessDate` matches and whose `StoreId` matches.
  - `CashSales` = sum over `PaymentSplit` where `PaymentMode = Cash` and parent `Payment`/`Sale` falls on the business date (via the sale's `PostedAt` mapped to business date using the current config; a shared `BusinessDayMapper` helper is used).
  - `RefundCash` = sum over `RefundTransaction` where `RefundMode = Cash` and business date matches.
  - `CollectionCash` = sum over `CustomerCollection` where `CollectionMode = Cash` and `CollectedAt` maps to business date.
  - `CollectionNonCash` = same but non-cash, surfaced separately.
  - `SupplierPaymentCash` = sum over `SupplierPayment` where `PaymentMode = Cash` and business date matches.
  - `PaidIn` = sum over `CashMovement` where `Type = PaidIn` and business date matches.
  - `PaidOut` = sum over `CashMovement` where `Type = PaidOut` and business date matches.
  - `ExpectedCash` = `OpeningFloat + CashSales - RefundCash + CollectionCash - SupplierPaymentCash + PaidIn - PaidOut`. Store-credit redemption is not included (D3).
  - `CountedCash` = sum of `ShiftClose.CountedCash` for the day's closes (versioned closes only the non-superseded version contributes; superseded versions are surfaced as `CountedCashSuperseded` for audit, not included in the live total).
  - `Variance` = `CountedCash - ExpectedCash`.
  - `CreditSalesToday` = sum over `CustomerLedger` where `ReferenceType = "Sale"` and business date matches.
  - `StoreCreditRedeemedToday` = sum over `StoreCreditLedger` where `ReferenceType = "Redemption"` and business date matches.
  - `CollectionsOfOldDues` = sum over `CustomerCollection` where the customer's linked `CustomerLedger` `AmountDelta` predates the business date and `CollectedAt` maps to today (D4's distinction; derived, not a stored column).
  - `ReversalsToday` = sum over `CustomerCollection` where `ReversedAt` maps to business date.
  - `ApprovalsConsumedToday` = count of `ApprovalToken` where `ConsumedAt` maps to business date, grouped by `Purpose`.
  - `SalesNet`, `SalesTax`, `SalesGross`, `ReturnsNet` - surfaced by joining posted documents; these are read-only and are the same definitions Phase F will use.
- Each line is `(string Name, decimal Amount, string Source, string? Notes)` and the whole object carries `(DateOnly BusinessDate, Guid StoreId, string TimezoneId, TimeSpan CutoffLocal, DateTime GeneratedAtUtc)` so a report is reproducible.
- Handlers are query-only; no writes.

### 4.8 GetShopConfig and SetupShopConfig

- Files: `Features/ShopConfig/Get/...`, `Features/ShopConfig/Setup/...`; `Controllers/ShopConfigController.cs`.
- `Get` returns current row or defaults (D9).
- `Setup` upserts; validates `BusinessDayCutoffLocal` in `[00:00, 23:59]` with minute granularity, `TimezoneId` is a valid IANA id via `TimeZoneInfo.FindSystemTimeZoneById`, `CashierCashVarianceLimit >= 0`.

### 4.9 RequestShiftReopenToken and RequestCashVarianceToken

- Files: `Features/Approvals/RequestShiftReopenToken/...`, `Features/Approvals/RequestCashVarianceToken/...`.
- Reuse the existing `VerifyManagerPin_Handler` flow. Each takes the payload (shiftId + reason, or shiftId + expected + counted + reason) and returns a token whose `ApprovedPayloadHash` is the canonical-payload hash. The handler does not consume; the consuming handler (ReopenShift or CloseShift) consumes.
- The two new endpoints live on `ShiftsController` (`POST /api/shifts/{id}/reopen-token`, `POST /api/shifts/{id}/variance-token`) so the client does not have to know about a separate approvals controller.

### 4.10 Controllers

`ShiftsController`:

- `POST /api/shifts` -> `OpenShift`
- `POST /api/shifts/{id}/cash-movements` -> `RecordCashMovement`
- `POST /api/shifts/{id}/close` -> `CloseShift`
- `POST /api/shifts/{id}/reopen` -> `ReopenShift`
- `POST /api/shifts/{id}/reopen-token` -> `RequestShiftReopenToken`
- `POST /api/shifts/{id}/variance-token` -> `RequestCashVarianceToken`
- `GET  /api/shifts/{id}` -> `GetShift`
- `GET  /api/shifts` -> `ListShifts`

`ReconciliationController`:

- `GET /api/reconciliation/daily?businessDate=...&storeId=...` -> `GetDailyReconciliation`

`ShopConfigController`:

- `GET /api/shop-config` -> `GetShopConfig`
- `PUT /api/shop-config` -> `SetupShopConfig`

Route names follow the observed pattern in `CustomersController` and `GstConfigController`; kebab-case segments, plural resource names, id in path. The `/reconciliation/daily` shape mirrors the singular-resource-plus-subpath convention used by `/api/customers/{id}/purchase-history` and `/api/customers/{id}/spending-summary`.

---

## 5. Concurrency and correctness

### 5.1 Open-shift race

Two concurrent `OpenShift` requests for the same (tenant, store, cashier) race the partial unique index. The loser receives a `ShiftAlreadyOpen` validation error; the winner commits. The handler catches `DbUpdateException` with a unique-constraint violation on `uq_shifts_open_per_cashier` and translates it to the typed error. A test opens two shifts concurrently via `Task.WhenAll` and asserts exactly one succeeds.

### 5.2 Close race

Two concurrent `CloseShift` requests for the same shift race on `SELECT ... FOR UPDATE` on the `Shift` row. The first locks, computes, writes `ShiftClose` with `Version = 1`, sets `Shift.Status = Closed`, commits. The second acquires the lock, reads `Status = Closed`, and returns `ShiftAlreadyClosed`. No partial close, no duplicate `ShiftClose` rows. A test asserts `ShiftClose` count is 1 after the race.

### 5.3 Reopen-then-close race

A concurrent `ReopenShift` and `CloseShift` on the same shift both take `FOR UPDATE` on the `Shift` row; serial order is guaranteed. If reopen wins, the close sees `Status = Open` and proceeds (legitimately - the shift has been reopened). If close wins, the reopen sees `Status = Closed` and proceeds (legitimately - the shift has just been closed). Both outcomes are valid; what is forbidden is a re-close writing `Version = 1` twice. The `uq_shift_closes_shift_version` index prevents that at the database level; the handler translates the violation to `ConcurrentCloseConflict`.

### 5.4 Token replay race

Two concurrent `CloseShift` attempts with the same `VarianceApprovalTokenId`: both load the token `FOR UPDATE` (serialized by row lock); the first consumes it (`ConsumedAt = UtcNow`), commits; the second sees `ConsumedAt IS NOT NULL` and returns `ApprovalTokenAlreadyConsumed`. No double-consumption. Token `ApprovedPayloadHash` is checked before consumption, so a token for a different shift or a different variance amount is rejected with `ApprovalTokenPayloadMismatch` before any state changes. A test exercises both.

### 5.5 Multi-cashier reconciliation arithmetic

D1 permits multiple concurrent shifts per store. The reconciliation for a day sums `OpeningFloat` across all shifts whose `BusinessDate` matches. If two cashiers each opened a float of 500 on the same day, expected cash includes 1000 of float. This is correct only if the physical drawer actually held 1000; a shared-drawer shop where two cashiers each record a 500 float but the drawer holds 500 has overstated expected cash by 500. The reconciliation surfaces `OpeningFloat` as its own line so this can be spotted; the ADR does not attempt to solve the shared-drawer problem (Section 7 limitation). Day-1 guidance: each cashier is responsible for their own drawer; a shared drawer is modeled as a handover, which is out of scope.

### 5.6 Idempotency of reconciliation reads

`GetDailyReconciliation` is a pure read; no side effects; safe to retry. Its output carries `GeneratedAtUtc` and the current `ShopConfiguration` values, so a report can be compared across runs and any drift traced to config changes rather than data changes.

---

## 5b. Failure and compensation

### 5b.1 Reopen is a state transition, not a data edit

Reopen does not modify the original `ShiftClose`. It sets `Shift.Status = Open`, nulls `Shift.ClosedAt`/`ClosedByUserId`, and records `ReopenApprovalTokenId` + reason. The original `ShiftClose` remains attached to `Shift.CurrentCloseId` until the re-close creates a new close and advances the pointer. Therefore `ShiftClose(C1)` is never lost, and `Shift.CurrentCloseId = C2` after re-close. Both are queryable; a report that wants the close-as-of-a-past-time reads `C1`; a report that wants the latest reads `Shift.CurrentCloseId`.

### 5b.2 Reversing a reopen

A reopen is itself irreversible in the sense that its token is consumed and its `ReopenReason` is recorded; there is no "un-reopen" that deletes the reopen record. If a reopen was erroneous, the correct action is to re-close (creating `C2`), or to take a further controlled action. This matches the "no silently edited history" principle; the "error correction" is a new state, not a state removal.

### 5b.3 Reconciliation after reopen

If a shift is reopened and then closed again with a different counted cash, the day's reconciliation sums only the non-superseded close (`Shift.CurrentCloseId`). `CountedCashSuperseded` surfaces the old close for audit; `CountedCash` reflects the new. A test asserts both.

### 5b.4 Token lifecycle and audit trail

Every token consumed by Phase E has `ConsumedAt`, `ReferenceEntityType` (`"ShiftClose"` or `"Shift"`), and `ReferenceEntityId`. Querying `ApprovalTokens` where `ConsumedAt` is today and `Purpose IN (ShiftReopen, CashVarianceException)` reproduces the day's approvals. This is the "approvals consumed today" reconciliation line (Section 4.7). No token can be consumed twice; no token can be consumed after `ExpiresAt`; no token with a mismatched `ApprovedPayloadHash` can be consumed.

---

## 6. Known limitations

- L1: Store-credit expiry sweep remains deferred (ADR 004 D12). Phase E does not implement it.
- L2: Shared physical drawer between two cashiers is not modeled. Two concurrent shifts on one drawer overstate expected cash by the second cashier's opening float. Guidance is per-cashier drawer.
- L3: `StoreId` is a logical grouping only. The repo has `Tenant` but no `Store` entity. Phase E stamps `StoreId` and would be served by a future `Store` entity; for Day 1, `StoreId` is set to the tenant id by convention. This is documented, not silently hidden.
- L4: Business-date attribution is not backfilled to prior-phase documents. Pre-Phase-E daily totals are reportable by Phase F from `PostedAt` mapped through the current cutoff, but the mapping is not stable across cutoff changes. Phase F must document this.
- L5: No auto-close at cutoff (permanent non-feature, per DEC-08 item 5).
- L6: No generalized rules engine for thresholds (permanent non-feature, per DEC-06 item 9).
- L7: The `CashMovement.Reason = Other` free-text `ReasonDetail` is not sanitized beyond length. Formula-injection protection is Phase F's export concern, not Phase E's storage concern; Phase F must sanitize on export.
- L8: Reopen has no time limit. A shift closed last week can be reopened today. This is a deliberate simplicity choice; if the owner wants a bounded reopen window, it is a future controlled amendment.

---

## 7. Consequences

### 7.1 What this enables

- Phase F can build the FD-09 reports on top of `GetDailyReconciliation` without re-deriving expected cash, variance, credit-today, store-credit-redeemed-today, or approvals-consumed-today. The reconciliation line set is the contract.
- Phase G can run the golden-day fixture end to end: open float 500, sell, refund, collect old due, pay supplier, adjust float, close with counted cash, and reconcile. The expected values (cash 466, closing stock 13/806, customer due 20, supplier due 230, margin 76) are derivable from `GetDailyReconciliation` plus the existing inventory/sales/AP/AR reads.
- The variance and reopen authority paths are auditable through `ApprovalTokens` and `AuditLogs`, satisfying DEC-06 items 5, 6, and DEC-08 items 8, 9.

### 7.2 What this blocks or defers

- Report exports and formula-injection protection remain Phase F.
- Golden-day fixture remains Phase G.
- Store-credit expiry sweep remains a deferred limitation inherited from ADR 004.
- No auto-close at cutoff, ever (DEC-08 item 5).

### 7.3 Reversibility

Every Phase E table is additive. Dropping the tables removes the feature without touching prior data. Every state transition (open, close, reopen, re-close) is recorded in row form; no destructive overwrites. Every approval is a consumed token with a payload hash; no untraceable authorization. If Phase E is de-scoped, the migration can be rolled back (the tables are new) and prior phases are unaffected; only the new tables and the two appended enum values would be removed from code, and the append-only enum additions are harmless if left in place.

---

## 8. References

- ADR 004 - Customer Credit Limits, Store Credit, and Collections (Phase D).
- ADR 003 - Supplier Bills, 3-Way Match, APLedger (Phase C).
- ADR 002 - Refund Reservation Model (Phase B).
- ADR 001 - Costing Model (Phase A).
- DEC-06 - Permissions, limits, approvals.
- DEC-08 - Business day and closing.
- DEC-09 - Rounding and precision.
- DEC-10 - Inventory costing.
- GitHub #5 Section 6 - Owner decisions confirmed (maintainer reply to aliyaarasheed).
- C4 Phase D Closure, Section 7 - Phase E handoff.
- C4 Phase C/D Closure, Section 7 - Tooling constraints (carried forward into Phase E execution).