# C4 ADR 003 - Supplier Bills, 3-Way Match, and AP Ledger

- **Phase:** C4 (Complete Shop Operations and Reconciliation)
- **Status:** Proposed
- **Decision owner:** Owner (per DEC-06, DEC-08, DEC-09, DEC-10 and C4 §5/§6/§7/§8 approvals on GitHub #5)
- **Date:** 2026-11-12
- **Supersedes:** none
- **Related decisions:** DEC-06 (permissions/limits), DEC-08 (business day/close), DEC-09 (rounding/precision), DEC-10 (costing), C4 §5 (supplier bill/GRN matching), C4 §6 (credit limits - receivable side, Phase D), C4 §7 (damaged stock), C4 §8 (pending refund reservations)
- **Predecessor designs:** C4_ADR_001_Costing_Model.md, C4_ADR_002_Refund_Reservation_Model.md (with 2 amendments)

---

## Context

Phase A (ADR 001) established moving weighted-average costing with per-event `StockCostLayer` rows, sale-time cost snapshots on `SaleItem`, and per-movement cost audit on `InventoryLedger`. Phase B (ADR 002) established per-line refund reservations with a DB-level race defense, a state machine with terminal states, and a 60-second lazy sweep.

Phase C is the purchasing and payable side of the loop. C3 completed a sale; Phase A made the sale cost defensible; Phase B made refunds race-safe. Phase C must do the equivalent for the money and stock flowing **into** the shop: purchase orders, goods receipts, supplier bills, supplier payments, purchase returns, and payable reconciliation - with the same invariants of immutability, audit, and structural race protection.

Current schema state (verified against `phase-c4-costing` at `76a7d24` and the state of the `BoutiquePOS-main` repo at discovery time, 2026-11-12):

| Location | Present? | Notes |
|---|---|---|
| `PurchaseOrder`, `PurchaseOrderLineItem` | Yes | Existing. No link to a bill. |
| `GoodsReceipt`, `GoodsReceiptLineItem` | Yes | Existing. `ActualCostPrice` on the line is the cost source for Phase A. No billed-quantity tracking. |
| `Supplier`, `SupplierContact` | Yes | Existing. `SupplierContact` is a required end of a 1:1 relationship (see §17 `[10622]` constraint). |
| `SupplierBill`, `SupplierBillLineItem` | **No** | Not present. New in Phase C. |
| `SupplierPayment` | **No** | Not present. New in Phase C. |
| `PurchaseReturn`, `PurchaseReturnLineItem` | **No** | Not present. New in Phase C. |
| `SupplierLedger` | **No** | No AP-side ledger of any kind. New in Phase C. |
| `InventoryLedger` | Yes | Stock-side only. Fields: `ProductVariantId`, `MovementType`, `ReferenceId`, `QuantityBefore/Change/After`, `UnitCost?`, `CostDelta?`, `Reason`, `CreatedByUserId`, `OccurredAt`. |
| `MovementType` enum | Partial | Values: `StockEntry`, `Adjustment`, `Sale`, `SaleReturn`, `Exchange`, `GoodsReceipt`. **No** `PurchaseReturn`, `DamagedStock`, `WriteOff`, `Reinstatement`. |
| `InventoryStock` | Yes | `QuantityOnHand`, `AverageCost?`, `TotalCostValue?`. **No** damaged / quarantined / written-off columns. |
| `ManagerApprovalToken` | Yes | C3. Strongly sale-bound: `SaleId` FK, unique filtered index on `SaleId`. `ApprovedPayloadHash` covers sale payload. Not reusable for non-sale approvals without refactor. |

Consequences of the current state:

- A supplier bill cannot be recorded. Supplier obligations are invisible in the schema.
- Three-way matching (PO ? GRN ? Bill) cannot be enforced. A bill without a receipt, or a receipt without a bill, or a receipt billed twice, cannot be structurally detected.
- Supplier balances cannot be derived from posted facts. Any AP report would be a guess.
- Purchase returns cannot be recorded with a linked cost basis. Phase A handles customer returns but not supplier returns.
- Damaged and quarantined stock cannot be represented. A damaged return currently has nowhere to go that is not "sellable stock" or "discarded".
- Approval tokens exist for sales only. Bill discrepancy approval, purchase return approval, and damaged-stock write-off approval have no mechanism.
- The golden-day fixture (C4 §14) cannot reconcile. Supplier due 230.00 and damaged stock separation cannot be persisted.

DEC-05 through DEC-10 (all approved on GitHub #5) specify the required behaviour. This ADR specifies how that behaviour is represented, matched, posted, and reconciled.

---

## Decision

The decision has nine numbered parts: five business decisions (§1-§5), four invariants (§6-§9), then the entity, enum, state-machine, concurrency, ledger, disposition, approval-token, constraint, migration, test, and closure sections (§10-§20).

### §1 - AP ledger is a full entity, not a balance on documents

**Decision:** Introduce `SupplierLedger` as a first-class ledger entity, mirroring `InventoryLedger`. One row per AP-affecting movement (bill posted, payment posted, purchase return credit, adjustment, write-off). Supplier payable balance is `SUM(SupplierLedger.AmountDelta) WHERE SupplierId = X`. **No** `PaidAmount` or `OutstandingAmount` columns on `SupplierBill`. **No** separate `SupplierBillAllocation` table - a payment-to-bill allocation is a `SupplierLedger` row with `ReferenceId = billId`.

**Rationale:** (a) symmetry with `InventoryLedger`; (b) the maintainer's decision language uses "ledger" four times across §5, §6, and §8; (c) closure reconciles trivially as "ledger rows sum to balance"; (d) unapplied and partial payments require a row, not a column.

**Alternative considered:** balance-on-documents (rejected: cannot represent unapplied payments without inventing an allocation table; asymmetric with Phase A; ageing queries become fragile).

### §2 - Damaged stock is columns on `InventoryStock`, not a separate disposition entity

**Decision:** Six new columns on `InventoryStock`: `DamagedQuantity` (`numeric(18,3)`, default 0), `QuarantinedQuantity` (`numeric(18,3)`, default 0), `WrittenOffQuantity` (`numeric(18,3)`, default 0), `DamagedCostValue` (`numeric(18,2)`, nullable), `QuarantinedCostValue` (`numeric(18,2)`, nullable), `WrittenOffCostValue` (`numeric(18,2)`, nullable). **No** `StockDisposition` entity. **No** location tracking. **No** batch tracking.

**Rationale:** (a) maintainer explicitly declined WMS scope; (b) four dispositions is the complete set from DEC-07; (c) quantity and value both needed for reporting; (d) promotion back to sellable is a handler, not a schema concern.

**Alternative considered:** separate `StockDisposition` entity (rejected: WMS shape, over-built for scope).

### §3 - Shape 1: match state on the bill line, not a separate match table

**Decision:** `SupplierBillLineItem` carries `MatchedGoodsReceiptLineItemId : Guid?`, `MatchState : SupplierBillLineMatchState`, `MatchedQuantity : decimal(18,3)?`, `MatchedUnitCost : decimal(18,4)?`, `VarianceQuantity : decimal(18,3)?`, `VarianceUnitCost : decimal(18,4)?`. **No** `SupplierBillLineMatch` table. Multiple bill lines may match the same `GoodsReceiptLineItem` (partial billing). One bill line matches at most one GR line.

**Rationale:** (a) DEC-05 "per-line partial matching" means per bill line, not per GR line; (b) no-duplicate-billing is an aggregate over bill lines, cleaner than a match table invariant; (c) `FOR UPDATE` on `goods_receipt_line_items` gives serialization directly; (d) six entities not seven; (e) Phase A/B precedent: state lives on the line.

**Alternative considered:** separate `SupplierBillLineMatch` N:M table (rejected: no independent lifecycle; invariant checking becomes multi-row; harder to audit).

### §4 - Purchase return valuation: three-tier fallback

**Decision:** When creating a `PurchaseReturnLineItem`, resolve the cost basis in tier order:

1. `GoodsReceiptLineItem.ActualCostPrice` (linked via the return line's original receipt reference) - exact, `IsEstimated = false`.
2. `InventoryStock.AverageCost` (at time of return) - estimated, `IsEstimated = true`, `EstimatedReason = "Original receipt cost untraceable; estimated from current AverageCost"`.
3. `0.00` (when both above are null) - estimated-zero, `IsEstimated = true`, `EstimatedReason = "No traceable cost; zero recorded for audit"`.

`IsEstimated` (`bool`, default false) and `EstimatedReason` (`string?`, max 500) live on `PurchaseReturnLineItem` - same pattern as `StockCostLayer.EstimatedReason`.

**Rationale:** (a) `0.00` as the only fallback is misleading in reports; (b) blocking on untraceable cost blocks legitimate business events; (c) matches Phase A's backfill philosophy of proceeding with a flagged estimate.

**Alternative considered:** (A) block, (C) always `0.00` - both rejected per rationale above.

### §5 - No `PayableBalance` on `Supplier`

**Decision:** Supplier payable balance is derived from `SupplierLedger` only. No denormalized column on `Supplier`. Scaling path (if needed): materialized view or nightly snapshot - not a denormalized column. Same principle as Phase A's `InventoryStock.TotalCostValue`, which derives from layers.

**Rationale:** single source of truth; no drift; reports are the audit.

**Alternative considered:** denormalize `PayableBalance` (rejected: breaks ledger-sum invariant; invites stale reads; asymmetric with Phase A).

### §6 - Invariant: purpose-prefixed payload hash

The input to `ApprovalToken.ApprovedPayloadHash` (SHA-256 hex, 64 chars) is `"Purpose|" + canonical(payload)`. Purpose is the string form of the token's `Purpose` enum. This makes a sale-discount token **cryptographically unusable** as a bill-discrepancy token even if the payload bytes happen to collide.

**Enforcement:** `ApprovalToken_Handler` recomputes the hash on consumption using the purpose supplied in the consuming command and rejects on mismatch. **Test:** attempt to consume a `Purpose=SaleDiscount` token on a bill-discrepancy command - must fail with `PayloadMismatch`, not `PurposeMismatch` (the hash check fires first; the failure mode is data-identical to a wrong-payload attempt, which is correct).

### §7 - Invariant: postable state

A `SupplierBill` may transition to `State = Posted` **only when every line is in a postable state**. Postable states are exactly `Matched` and `DiscrepancyApproved`. `Unmatched`, `MatchPending`, `DiscrepancyPendingApproval`, and `DiscrepancyRejected` are non-postable.

**Enforcement:** bill-posting handler reads all lines under the same transaction, verifies postable, transitions bill state with `rowsAffected == 1`. **Test:** any non-postable line blocks the post; state is unchanged; no `SupplierLedger` rows created.

**Rationale:** DEC-05 "discrepancies require review" is structural, not advisory. `Matched` and `DiscrepancyApproved` are functionally equivalent for downstream logic but kept distinct in the enum for audit/reporting (one matched cleanly, the other was approved under variance).

### §8 - Invariant: `QuantityOnHand` excludes all non-sellable states

`InventoryStock.QuantityOnHand` is **sellable stock only**. It never includes `DamagedQuantity`, `QuarantinedQuantity`, or `WrittenOffQuantity`. Sales read `QuantityOnHand`; reports read all four columns separately; promotion back to sellable moves quantity from a disposition column into `QuantityOnHand` transactionally with a `MovementType.Reinstatement` ledger row.

**Enforcement:** every handler that touches stock updates the correct column set under the same transaction. `InventoryStockConfiguration` has no compute expression; the invariant lives in handlers, verified by test. **Test:** a sale return with `Damaged` disposition increments `DamagedQuantity`, not `QuantityOnHand`; a subsequent sale of the returned unit is rejected for insufficient `QuantityOnHand`.

### §9 - Invariant: Phase A cost reconciliation preserved

After Phase C stock movements (purchase return, damaged, write-off, reinstatement), `InventoryLedger` cost deltas must still sum to `InventoryStock.TotalCostValue` per variant per tenant. This is the Phase A closure invariant, restated for Phase C.

**Enforcement:** Phase C handlers that touch stock also write `InventoryLedger` rows with `UnitCost` and `CostDelta` populated, consistent with Phase A. **Test:** golden-day fixture stock-value reconciliation must still produce 806.00 at the end; a per-variant ledger-sum test on every fixture variant must agree with `TotalCostValue` after Phase C movements.

---

## §10 - Entity definitions

All entities extend `TenantAwareEntity`. All are additive to the schema - no drops, no renames of existing columns (except the deliberate `manager_approval_tokens` rename in §16).

### `SupplierBill`

| Field | Type | Notes |
|---|---|---|
| `SupplierId` | `Guid` | Required FK to `Supplier`. See §17 `[10622]` constraint. |
| `PurchaseOrderId` | `Guid?` | Optional. Null for PO-less direct purchasing. |
| `BillNumber` | `string` | Required. Supplier's invoice number, max 100. Unique per supplier among non-void bills. |
| `BillDate` | `DateOnly` | Required. Date on the physical bill. |
| `ReceivedDate` | `DateTime` | Required. When the shop received the bill (business-date aware per DEC-08). |
| `State` | `SupplierBillState` | `Draft`, `Posted`, `PartiallyPaid`, `Paid`, `Disputed`, `Voided`. |
| `SubTotal` | `decimal(18,2)` | Sum of line subtotals before tax. |
| `TaxTotal` | `decimal(18,2)` | Sum of line taxes. |
| `GrandTotal` | `decimal(18,2)` | `SubTotal + TaxTotal`. Immutable after `Posted`. |
| `Remarks` | `string?` | Max 1000. |
| `PostedAt` | `DateTime?` | Set on transition to `Posted`. |
| `PostedByUserId` | `Guid?` | |
| `VoidedAt` | `DateTime?` | Set on transition to `Voided`. |
| `VoidedByUserId` | `Guid?` | |
| `VoidReason` | `string?` | Max 500. Required when voided. |

### `SupplierBillLineItem`

| Field | Type | Notes |
|---|---|---|
| `SupplierBillId` | `Guid` | Required FK. Unique together with `LineNumber`. |
| `LineNumber` | `int` | 1-based within the bill. |
| `ProductVariantId` | `Guid` | Required. |
| `BilledQuantity` | `decimal(18,3)` | Quantity on the supplier's bill. |
| `BilledUnitCost` | `decimal(18,4)` | Unit cost on the bill. Up to 4 dp per DEC-09. |
| `LineSubTotal` | `decimal(18,2)` | `BilledQuantity * BilledUnitCost`, rounded to 2 dp. |
| `LineTaxRate` | `decimal(5,4)` | GST rate snapshot. |
| `LineTaxAmount` | `decimal(18,2)` | Computed at bill line creation. |
| `LineTotal` | `decimal(18,2)` | `LineSubTotal + LineTaxAmount`. |
| `MatchedGoodsReceiptLineItemId` | `Guid?` | Null when unmatched / PO-less. FK to `GoodsReceiptLineItem`. |
| `MatchState` | `SupplierBillLineMatchState` | See §11. |
| `MatchedQuantity` | `decimal(18,3)?` | Quantity confirmed against the GR line. |
| `MatchedUnitCost` | `decimal(18,4)?` | Cost confirmed against the GR line. |
| `VarianceQuantity` | `decimal(18,3)?` | `MatchedQuantity - BilledQuantity`. Signed. |
| `VarianceUnitCost` | `decimal(18,4)?` | `MatchedUnitCost - BilledUnitCost`. Signed. |
| `DiscrepancyApprovalTokenId` | `Guid?` | FK to `ApprovalToken` when `MatchState` in `{DiscrepancyApproved, DiscrepancyRejected}`. Null otherwise. |
| `MatchResolvedAt` | `DateTime?` | Set on transition into a postable or rejected state. |
| `MatchResolvedByUserId` | `Guid?` | |

### `SupplierPayment`

| Field | Type | Notes |
|---|---|---|
| `SupplierId` | `Guid` | Required FK. |
| `PaymentDate` | `DateOnly` | Required. |
| `Amount` | `decimal(18,2)` | Total payment amount. |
| `PaymentMode` | `PaymentMode` | Reuses existing enum (`Cash`, `UPI`, `Card`, `BankTransfer`, `Cheque`, etc.). |
| `Reference` | `string?` | External ref (cheque number, UPI txn id), max 200. |
| `Remarks` | `string?` | Max 1000. |
| `PostedAt` | `DateTime` | |
| `PostedByUserId` | `Guid` | |

**Note:** Allocation of the payment to bills is **not** stored on `SupplierPayment`. It lives as `SupplierLedger` rows (`MovementType = PaymentPosted`, `ReferenceId = SupplierPaymentId`, plus a second row per allocation with `ReferenceId = SupplierBillId` for drill-down). Unapplied portion is the row whose `ReferenceId = SupplierPaymentId` has no corresponding `SupplierBillId` allocation rows. Section §14 specifies this.

### `PurchaseReturn`

| Field | Type | Notes |
|---|---|---|
| `SupplierId` | `Guid` | Required FK. |
| `GoodsReceiptId` | `Guid?` | Optional. Null when return is against a bill without a linked receipt. |
| `SupplierBillId` | `Guid?` | Optional. Null when return precedes billing. |
| `ReturnNumber` | `string` | Required. Internal, max 50. Unique per tenant. |
| `ReturnDate` | `DateOnly` | Required. |
| `State` | `PurchaseReturnState` | `Draft`, `Posted`, `Voided`. See §11. |
| `Reason` | `string` | Required, max 500. |
| `TotalQuantity` | `decimal(18,3)` | Sum of lines. |
| `TotalCostValue` | `decimal(18,2)` | Sum of line cost bases. |
| `PostedAt` | `DateTime?` | |
| `PostedByUserId` | `Guid?` | |
| `VoidedAt` | `DateTime?` | |
| `VoidedByUserId` | `Guid?` | |
| `VoidReason` | `string?` | Max 500. |

### `PurchaseReturnLineItem`

| Field | Type | Notes |
|---|---|---|
| `PurchaseReturnId` | `Guid` | Required FK. |
| `LineNumber` | `int` | 1-based. |
| `ProductVariantId` | `Guid` | Required. |
| `GoodsReceiptLineItemId` | `Guid?` | Traceability link. Null when untraceable. |
| `ReturnedQuantity` | `decimal(18,3)` | Required. |
| `UnitCost` | `decimal(18,4)` | Resolved via §4 three-tier fallback. |
| `CostValue` | `decimal(18,2)` | `ReturnedQuantity * UnitCost`. |
| `IsEstimated` | `bool` | True when cost came from tier 2 or 3. Default false. |
| `EstimatedReason` | `string?` | Max 500. Required when `IsEstimated = true`. |

### `SupplierLedger`

| Field | Type | Notes |
|---|---|---|
| `SupplierId` | `Guid` | Required FK. |
| `MovementType` | `SupplierLedgerMovementType` | See §11. |
| `ReferenceId` | `Guid` | Polymorphic. Resolves by `MovementType`: `SupplierBillId` for `BillPosted`, `SupplierPaymentId` for `PaymentPosted`, `PurchaseReturnId` for `PurchaseReturnCredit`, `ApprovalTokenId` for `Adjustment` / `WriteOff`. **Not a typed FK** - matches `InventoryLedger.ReferenceId` convention. |
| `AmountDelta` | `decimal(18,2)` | Signed. Positive = increases payable (bill posted). Negative = decreases payable (payment, purchase return credit, adjustment credit). |
| `BalanceAfter` | `decimal(18,2)` | Computed at insert under transaction lock. Optional audit aid. |
| `Reason` | `string` | Required, max 500. |
| `CreatedByUserId` | `Guid` | |
| `OccurredAt` | `DateTime` | Business-date aware per DEC-08. |

**Invariant:** `SUM(AmountDelta) WHERE SupplierId = X` equals the supplier's outstanding payable. No `PayableBalance` column on `Supplier` (§5).

---

## §11 - Enums

### `SupplierBillState`

```csharp
public enum SupplierBillState
{
    Draft,          // being edited; not posted; no ledger rows
    Posted,         // all lines postable, ledger row created, no payment yet
    PartiallyPaid,  // posted, some payment allocated
    Paid,           // posted, fully paid; terminal unless reversed
    Disputed,       // posted, but at least one line has open discrepancy
    Voided          // authorized reversal; terminal
}
```

**Postable-from:** `Draft -> Posted`, `Draft -> Voided`. **From `Posted`:** `Posted -> PartiallyPaid`, `Posted -> Paid`, `Posted -> Disputed`, `Posted -> Voided`. **From `PartiallyPaid`:** `PartiallyPaid -> Paid`, `PartiallyPaid -> Disputed`, `PartiallyPaid -> Voided`. **From `Disputed`:** `Disputed -> Posted` (after discrepancy resolved cleanly and no payment yet), `Disputed -> PartiallyPaid`, `Disputed -> Paid`, `Disputed -> Voided`. **Terminal:** `Paid` (only via authorized reversal to `Voided`), `Voided`.

### `SupplierBillLineMatchState`

```csharp
public enum SupplierBillLineMatchState
{
    Unmatched,                  // no GR line linked (PO-less or untraceable)
    MatchPending,               // GR line linked, tolerance not yet evaluated
    Matched,                    // clean match, within tolerance; postable
    DiscrepancyPendingApproval, // tolerance breached, awaiting ApprovalToken
    DiscrepancyApproved,        // approved under variance; postable
    DiscrepancyRejected         // rejected; not postable
}
```

**Postable:** `Matched`, `DiscrepancyApproved`. **Not postable:** the other four. Per §7.

### `PurchaseReturnState`

```csharp
public enum PurchaseReturnState
{
    Draft,   // being edited; no stock or ledger effect
    Posted,  // stock decremented, ledger row created, payable reduced
    Voided   // authorized reversal; compensating ledger row
}
```

### `SupplierLedgerMovementType`

```csharp
public enum SupplierLedgerMovementType
{
    BillPosted,          // +GrandTotal on bill post
    PaymentPosted,       // -Amount on supplier payment (negative delta)
    PaymentAllocated,    // informational row linking payment to bill; AmountDelta = 0
    PurchaseReturnCredit,// -TotalCostValue on purchase return post
    Adjustment,          // signed; authorized adjustments (e.g. rounding, dispute settlement)
    WriteOff             // -Amount; authorized write-off of an uncollectable payable
}
```

**Note on `PaymentAllocated`:** payments produce two ledger rows in the same transaction. One row (`PaymentPosted`, `ReferenceId = SupplierPaymentId`, `AmountDelta = -Amount`) reduces the supplier balance. Zero-or-more additional rows (`PaymentAllocated`, `ReferenceId = SupplierBillId`, `AmountDelta = 0`) record which bills the payment was allocated to, so bill-level drill-down is possible without a separate allocation table. **Only `PaymentPosted` affects the sum.**

### Extend `MovementType` (stock-side)

Add four values to the existing enum:

```csharp
// C4 Phase C - purchase and disposition movements
PurchaseReturn,  // stock returned to supplier
DamagedStock,    // stock moved sellable -> damaged
WriteOff,        // stock moved damaged -> written off
Reinstatement    // stock moved damaged -> sellable (authorized)
```

**Not added:** `Quarantine` is not a movement type; quarantined stock enters `QuarantinedQuantity` via `DamagedStock` (or a dedicated handler) and remains there until it becomes `WrittenOff` or is reinstated. Keeping the movement set small makes the ledger easier to reason about. If a later phase needs quarantine-specific movements, add them then.

### `StockDispositionKind` (string-only, no entity)

There is **no** `StockDisposition` entity (§2). Handlers that need to distinguish dispositions use a local string or the column they are updating (`DamagedQuantity` vs `QuarantinedQuantity` vs `WrittenOffQuantity`). Approval-token purposes (§16) carry the distinction when approval is required.

---

## §12 - State machines

### Supplier bill

| From | To | Trigger | Approval |
|---|---|---|---|
| `Draft` | `Posted` | Post handler, all lines postable | None (postable is the gate) |
| `Draft` | `Voided` | Authorized void | `Purpose = Void` |
| `Posted` | `PartiallyPaid` | Payment allocation < `GrandTotal` | None |
| `Posted` | `Paid` | Payment allocation = `GrandTotal` | None |
| `Posted` | `Disputed` | Any line enters discrepancy state post-post (rare; only via authorized amendment) | `Purpose = BillDiscrepancy` |
| `Posted` | `Voided` | Authorized void | `Purpose = Void` |
| `PartiallyPaid` | `Paid` | Final payment | None |
| `PartiallyPaid` | `Disputed` | See above | `Purpose = BillDiscrepancy` |
| `PartiallyPaid` | `Voided` | Authorized void | `Purpose = Void` |
| `Disputed` | `Posted` | All lines postable again, no payment yet | None |
| `Disputed` | `PartiallyPaid` | Resolved + payment allocation < `GrandTotal` | None |
| `Disputed` | `Paid` | Resolved + fully paid | None |
| `Disputed` | `Voided` | Authorized void | `Purpose = Void` |
| `Paid` | `Voided` | Authorized reversal of a paid bill | `Purpose = Reversal` + `Purpose = Void` (two tokens, or one token per action as the handler chooses - see §19 test) |

**Terminal states:** `Voided` (only via `Purpose = Reversal` to un-void is not permitted; un-void is a new bill). `Paid` is semi-terminal: only reversal to `Voided` is allowed, and only with `Purpose = Reversal`.

### Bill line match

| From | To | Trigger | Approval |
|---|---|---|---|
| `Unmatched` | `MatchPending` | GR line linked | None |
| `Unmatched` | `Matched` | PO-less direct bill posted, no GR to match against; special case - see below | None |
| `MatchPending` | `Matched` | Tolerance satisfied (`VarianceQuantity == 0` and `VarianceUnitCost == 0`) | None |
| `MatchPending` | `DiscrepancyPendingApproval` | Tolerance breached | None (the transition itself) |
| `DiscrepancyPendingApproval` | `DiscrepancyApproved` | Approval token consumed | `Purpose = BillDiscrepancy` |
| `DiscrepancyPendingApproval` | `DiscrepancyRejected` | Approval token rejected OR operator rejects | None |
| `DiscrepancyRejected` | `DiscrepancyPendingApproval` | Operator retries with corrected payload | None |
| `DiscrepancyApproved` | `Matched` | Bill not yet posted, corrected bill line replaces approved variance | None |

**PO-less direct bill:** the `MatchState` for a bill line with no `MatchedGoodsReceiptLineItemId` is set directly to `Matched` on bill-line creation. This is **not** an exception to the tolerance rule; it is a case where the "receipt" is the bill itself (decision §5: "Bill without GRN - allow an authorized unmatched payable; do not increase physical stock"). The handler distinguishes this case from a real match by inspecting `MatchedGoodsReceiptLineItemId IS NULL`. Reports that count "matched lines" filter on `MatchedGoodsReceiptLineItemId IS NOT NULL`.

### Purchase return

| From | To | Trigger | Approval |
|---|---|---|---|
| `Draft` | `Posted` | Post handler, stock decrement + ledger row created | `Purpose = PurchaseReturn` |
| `Draft` | `Voided` | Operator cancels | None |
| `Posted` | `Voided` | Authorized reversal; compensating stock + ledger | `Purpose = Reversal` |

### Damaged stock / disposition transitions

| From column | To column | Movement type | Approval |
|---|---|---|---|
| `QuantityOnHand` | `DamagedQuantity` | `DamagedStock` | None (a damaged return is a consequence, not a decision) |
| `QuantityOnHand` | `QuarantinedQuantity` | `DamagedStock` | `Purpose = DamagedStockWriteOff` (treated as same purpose for scope economy) |
| `DamagedQuantity` | `WrittenOffQuantity` | `WriteOff` | `Purpose = DamagedStockWriteOff` |
| `QuarantinedQuantity` | `WrittenOffQuantity` | `WriteOff` | `Purpose = DamagedStockWriteOff` |
| `DamagedQuantity` | `QuantityOnHand` | `Reinstatement` | `Purpose = DamagedStockReinstatement` |
| `QuarantinedQuantity` | `QuantityOnHand` | `Reinstatement` | `Purpose = DamagedStockReinstatement` |

**Promotion from `WrittenOffQuantity` back to `QuantityOnHand` is not permitted.** Written-off stock is terminal until a compensating adjustment (which is a new entry, not an un-write-off).

---

## §13 - Concurrency model

Two layers, mirroring Phase B's two-layer defense.

### Layer 1 - `SELECT ... FOR UPDATE` on `goods_receipt_line_items`

When posting a supplier bill line that has a `MatchedGoodsReceiptLineItemId`, the handler acquires `FOR UPDATE` on the `goods_receipt_line_items` row, computes the aggregate `SUM(MatchedQuantity) across non-void bill lines for that GR line`, and rejects the bill line if `aggregate + this line's quantity > GoodsReceiptLineItem.ReceivedQuantity`. **This is the primary defense** against over-billing a GR line, and it is the direct analog of Phase B's `FOR UPDATE` on `sale_items`.

**Transaction wrap:** the bill-post handler wraps the entire bill post (all lines, all ledger rows, all state transitions) in one explicit transaction. This is the same pattern as `SettleRefund_Handler` and `CompleteSale_Handler` - `CurrentTransaction is null` guard, join if one exists.

### Layer 2 - Filtered unique indexes

**`(SupplierId, BillNumber) WHERE State != 'Voided'`** - prevents two non-void bills with the same invoice number from the same supplier. This is the direct analog of Phase B's partial unique index on `(SaleReturnItemId) WHERE State IN ('Pending', 'Unknown')`.

**No partial unique index on `MatchedGoodsReceiptLineItemId`.** Multiple bill lines may legitimately match the same GR line (partial billing). The over-billing constraint is the aggregate check in Layer 1, not a uniqueness constraint. This is a deliberate departure from the Phase B pattern - do not copy the Phase B index forward.

**`(SupplierBillId, LineNumber)`** - one bill line per line number within a bill. Prevents duplicate line numbering. Purely structural, not a race defense.

**`(SupplierId, BillNumber)` unfiltered is NOT sufficient** - a voided bill must be permitted to be re-entered with the same number if the supplier reissues. The filter on `State != 'Voided'` is what makes the re-entry possible.

### Layer 3 (defense in depth) - handler contract

Every state transition in §12 is executed via `ExecuteUpdateAsync` with a `rowsAffected == 1` check. If `rowsAffected != 1`, the handler rolls back and returns `Conflict`. This is the same contract as Phase B.

### Duplicate-bill and duplicate-GR protection (summary)

- **Duplicate GR:** `GoodsReceipt` already has its own duplicate protection from Phase 9. Phase C does not weaken or duplicate it. **Test:** post the same GR twice, confirm the second is rejected and no `InventoryLedger` / `StockCostLayer` rows are created for the second attempt. This is a regression test for Phase 9 behavior, not new code.
- **Duplicate bill:** `(SupplierId, BillNumber) WHERE State != 'Voided'` unique index. **Test:** post the same bill twice, confirm the second is rejected and no `SupplierLedger` rows are created for the second attempt.
- **Duplicate billing of the same GR quantity:** aggregate check in Layer 1. **Test:** bill 4 of a 10-unit GR line on bill A, then bill 7 of the same GR line on bill B, confirm bill B is rejected (4 + 7 > 10); bill 6 succeeds.

### What `FOR UPDATE` locks (and does not lock)

**Locked:**
- `goods_receipt_line_items` - one row per GR line being billed
- `supplier_bills` - the bill being posted (to serialize state transitions)

**Not locked:** `suppliers` (payable balance is derived, not stored; no lock needed to read an aggregate), `inventory_stocks` (no stock effect from a bill - bill alone never changes `QuantityOnHand`, per decision §5), `supplier_ledger` (append-only, no row conflict).

**Lock ordering:** GR line -> bill -> ledger rows. If two bill posts contend on the same GR line, the second blocks at the `FOR UPDATE` and re-reads the aggregate after the first commits. No deadlock risk because there is one lock target per logical operation.

---

## §14 - AP ledger integration

`SupplierLedger` is the single source of truth for supplier payable balances. The following operations write to it, each inside the parent handler's transaction:

| Operation | Movement type | `AmountDelta` | `ReferenceId` |
|---|---|---|---|
| Bill posted | `BillPosted` | `+GrandTotal` | `SupplierBillId` |
| Bill voided (after posted) | `Adjustment` | `-GrandTotal` | `SupplierBillId` (with `Reason = "Bill voided"`) |
| Supplier payment | `PaymentPosted` | `-Amount` | `SupplierPaymentId` |
| Payment allocation (per bill) | `PaymentAllocated` | `0` | `SupplierBillId` |
| Purchase return posted | `PurchaseReturnCredit` | `-TotalCostValue` | `PurchaseReturnId` |
| Purchase return voided | `Adjustment` | `+TotalCostValue` | `PurchaseReturnId` |
| Manual adjustment (authorized) | `Adjustment` | signed | `ApprovalTokenId` |
| Write-off (authorized) | `WriteOff` | `-Amount` | `ApprovalTokenId` |

**Balance query:** `SELECT COALESCE(SUM(AmountDelta), 0) FROM supplier_ledger WHERE TenantId = @t AND SupplierId = @s`. **Ageing:** same query with `OccurredAt` bucket by business date. **No denormalized `PayableBalance` on `Supplier`** (§5).

**`BalanceAfter` is audit-only.** It is computed at insert under the same transaction that wrote the row, so it equals the running balance for a serialized write stream. It is **not** the source of truth for balance queries - if two writers somehow interleave on the same supplier (they cannot, because every write joins a serializable transaction on the supplier bill / payment / purchase return being posted, and the balance query is a read), the `SUM(AmountDelta)` is authoritative and `BalanceAfter` is evidence only. Reports read `SUM`.

**`ReferenceId` is polymorphic** (`Guid`, not typed FK) - matches `InventoryLedger.ReferenceId` convention. Resolves by `MovementType`. Query patterns that need typed traversal (e.g. "give me the bill for this ledger row") do so in the handler or report layer, not via FK navigation.

**Interaction with Phase B refunds:** customer refunds that are settled as store credit (Phase D) will eventually write to a `StoreCreditLedger`, not `SupplierLedger`. Supplier-side payments and purchase-return credits are the only Phase C writers. Phase D adds its own ledger; the two do not mix.

---

## §15 - Stock disposition integration

### Column layout (per §2)

| Column | Type | Default | Populated by |
|---|---|---|---|
| `DamagedQuantity` | `numeric(18,3)` | 0 | `DamagedStock` movement |
| `QuarantinedQuantity` | `numeric(18,3)` | 0 | `DamagedStock` movement (with quarantine reason) |
| `WrittenOffQuantity` | `numeric(18,3)` | 0 | `WriteOff` movement |
| `DamagedCostValue` | `numeric(18,2)` | NULL | Written alongside `DamagedQuantity` |
| `QuarantinedCostValue` | `numeric(18,2)` | NULL | Written alongside `QuarantinedQuantity` |
| `WrittenOffCostValue` | `numeric(18,2)` | NULL | Written alongside `WrittenOffQuantity` |

**All six are nullable-with-zero / nullable-with-null** so no backfill is needed and existing rows remain valid.

### Invariants (§8)

1. `QuantityOnHand` excludes damaged/quarantined/written-off.
2. `DamagedCostValue`, when non-null, equals `DamagedQuantity * AverageCost` at the time of the movement (weighted average of the surviving sellable stock, not a per-unit historical cost - this matches Phase A's moving weighted average).
3. Total inventory value for a variant = `TotalCostValue + DamagedCostValue + QuarantinedCostValue + WrittenOffCostValue` (with NULL treated as 0).
4. Sales validation reads `QuantityOnHand` only. A damaged unit cannot be sold even if the value exists on the books.

### Flow: sale return with damaged disposition

1. `ProcessReturn_Handler` (Phase B) creates `SaleReturnItem` as before.
2. **New:** if `SaleReturnItem.Disposition = Damaged` (add to `SaleReturnItem` in Phase C migration), the handler increments `InventoryStock.DamagedQuantity` by the returned quantity and `DamagedCostValue` by `quantity * AverageCost`, writes an `InventoryLedger` row with `MovementType = DamagedStock`, and does **not** increment `QuantityOnHand`.
3. **New:** if disposition is `Quarantine`, same but increments `QuarantinedQuantity` / `QuarantinedCostValue`; reason string is "Returned damaged - quarantined".
4. If disposition is `Resellable` (default), behavior is unchanged from Phase B - `QuantityOnHand` increments as today.

**`SaleReturnItem.Disposition` is a new enum field, `SaleReturnDisposition`:** `Resellable`, `Damaged`, `Quarantined`, `WrittenOff` (the last is rare at return time but supported for completeness). Migration adds the column with default `Resellable` - existing rows unaffected. This is additive to Phase B, not a change to it.

### Flow: disposition promotion

Promotion handler (`DamagedStockPromote_Handler` or similar) requires `Purpose = DamagedStockReinstatement` approval token. Under transaction: `FOR UPDATE` on `inventory_stocks`, verify `DamagedQuantity >= requested`, decrement `DamagedQuantity`, increment `QuantityOnHand`, adjust both value columns by `quantity * AverageCost` (or reuse the cost recorded at demotion time - decision to be made at schema time), write `InventoryLedger` row with `MovementType = Reinstatement`, consume token. `rowsAffected == 1` contract.

### Flow: write-off

Write-off handler requires `Purpose = DamagedStockWriteOff`. `FOR UPDATE` on `inventory_stocks`, verify `DamagedQuantity >= requested` (or quarantined), decrement source column, increment `WrittenOffQuantity`, adjust value columns, write `InventoryLedger` row with `MovementType = WriteOff`. **Write-off does not touch `SupplierLedger`** - the payable to the supplier is unaffected by the shop's decision to discard goods. If the write-off should also reduce a supplier payable (e.g. supplier agrees to credit), that is a separate `PurchaseReturn` with `Purpose = PurchaseReturn`.

---

## §16 - Approval-token generalization

Rename `ManagerApprovalToken` -> `ApprovalToken`. Add three fields, drop one, migrate existing rows. **This is the only destructive schema change in Phase C** (though it is guarded: the drop is only after backfill).

### Entity changes

| Change | Field | Type | Notes |
|---|---|---|---|
| Add | `Purpose` | `ApprovalPurpose` enum, stored as string, max 50 | `SaleDiscount`, `BillDiscrepancy`, `PurchaseReturn`, `DamagedStockWriteOff`, `DamagedStockReinstatement`, `Void`, `Reversal`, `Adjustment` |
| Add | `ReferenceEntityType` | `string`, max 50 | Human-readable entity name: `"Sale"`, `"SupplierBillLineItem"`, `"PurchaseReturn"`, `"InventoryStock"`, `"SupplierLedger"`. Matches EF `FindEntityType().GetTableName()` convention where possible, but uses C# type names for stability. |
| Add | `ReferenceEntityId` | `Guid?` | Set on consumption. Null before. |
| Drop | `SaleId` | `Guid?` | Backfilled into `ReferenceEntityId` with `ReferenceEntityType = "Sale"`, `Purpose = SaleDiscount`. |

**Unchanged:** `CashierUserId`, `ManagerUserId`, `IssuedAt`, `ExpiresAt`, `ConsumedAt`, `ApprovedPayloadHash` (semantics only change: hash input is now `"Purpose|" + canonical(payload)`).

### Enum

```csharp
public enum ApprovalPurpose
{
    SaleDiscount,
    BillDiscrepancy,
    PurchaseReturn,
    DamagedStockWriteOff,
    DamagedStockReinstatement,
    Void,
    Reversal,
    Adjustment
}
```

Adding a purpose is a code change (enum), not a schema change (stored as string, max 50). This is deliberate - purposes are curated, not user-defined.

### Index changes

Drop: `Index(SaleId).IsUnique().HasFilter("\"SaleId\" IS NOT NULL")`.

Add: `Index(ReferenceEntityType, ReferenceEntityId).IsUnique().HasFilter("\"ReferenceEntityId\" IS NOT NULL AND \"ConsumedAt\" IS NULL")`.

**What this preserves:** one *active* (unconsumed) token per reference entity. Once consumed, a new token may be issued against the same entity if policy requires (e.g. a rejected discrepancy can be retried with a new approval). The filter on `ConsumedAt IS NULL` is the exact analog of Phase B's `WHERE State IN ('Pending', 'Unknown')` on refund reservations - it enforces "one live claim per entity".

### Consumption contract

Consuming handlers now do:

1. Read token by Id under `FOR UPDATE`.
2. Verify `ConsumedAt IS NULL`.
3. Verify `ExpiresAt > now` (60s window, unchanged from C3).
4. Verify `Purpose` matches the consuming command's expected purpose.
5. Recompute `ApprovedPayloadHash` using `"Purpose|" + canonical(payload)` from the incoming command and compare to stored hash. Reject on mismatch.
6. `UPDATE ... SET ConsumedAt = now(), ReferenceEntityId = @id WHERE Id = @tokenId AND ConsumedAt IS NULL`. `rowsAffected == 1` check.
7. If any step fails, no state change beyond the rollback of the parent transaction.

**The payload canonicalization function is per-purpose.** A `SaleDiscount` payload is the sale items+amounts; a `BillDiscrepancy` payload is the bill line's matched and billed quantities and costs. Each purpose has its own canonical form, and the `"Purpose|"` prefix prevents cross-purpose replay even if two canonical forms happen to produce identical bytes (they would not, but the prefix makes the guarantee structural rather than contingent).

### Impact on `CompleteSale_Handler` (existing C3 code)

**Changes:**
- Read `token.ReferenceEntityId` instead of `token.SaleId`.
- Pass `Purpose = SaleDiscount` when verifying.
- Hash recomputation uses `"SaleDiscount|" + canonical(salePayload)`.

**Does not change:** the consumption timing (inside `CompleteSale`'s transaction), the 60s window, the single-use enforcement, the rollback semantics.

**Test updates:** `CompleteSaleManagerApprovalTests.cs` - property rename from `SaleId` to `ReferenceEntityId`, purpose assertion added. **No assertions are weakened**; the migration preserves the existing invariant ("one active token per sale").

---

## §17 - Constraint: `[10622]` supplier query filter

`Supplier` is a tenant-scoped entity with a global query filter. `SupplierContact` is a required end of a 1:1 relationship to `Supplier` (`HasForeignKey<SupplierContact>(c => c.SupplierId)` with `OnDelete(Cascade)` in `SupplierConfiguration`). This produces EF warning `[10622]` ("entity has a global query filter which is not applied to the required end of the relationship"). The warning is pre-existing and tracked as a separate backlog ticket.

**Phase C inherits this constraint.** `SupplierBill`, `SupplierPayment`, and `PurchaseReturn` all have required FK to `Supplier`. Querying any of them will produce the same `[10622]` warning when navigation to `Supplier` is projected.

**Decision: accept the warning. Do not fix in Phase C.** Mirrors existing `SupplierContact` behavior. The warning is a design-time signal, not a runtime bug. Any query that needs to reach `Supplier` from a Phase C entity should either project the supplier fields explicitly (without navigation) or use `Include(s => s.Supplier)` where the filter is intentionally wanted. The filter itself is correct (tenant isolation); the warning is about the required-relationship shape, not the filter semantics.

**Backlog entry:** `[10622]` remains open. Phase C adds three more entities to its scope, documented here so the eventual fix covers them all in one ticket rather than three.

---

## §18 - Migration path

All schema changes are additive except the deliberate `ApprovalToken` rename in §16. Five migrations, ordered to minimize downtime and to keep each one independently reviewable:

### Migration 1 - `C4_SupplierBillFoundation`

Creates:

- Table `supplier_bills` (`SupplierBill` entity)
- Table `supplier_bill_line_items` (`SupplierBillLineItem` entity)
- Table `supplier_payments` (`SupplierPayment` entity)
- Table `purchase_returns` (`PurchaseReturn` entity)
- Table `purchase_return_line_items` (`PurchaseReturnLineItem` entity)
- Table `supplier_ledgers` (`SupplierLedger` entity)
- Enums: `SupplierBillState`, `SupplierBillLineMatchState`, `PurchaseReturnState`, `SupplierLedgerMovementType`, `ApprovalPurpose` (used by Migration 3 as well)
- Enum column additions on existing tables: `SaleReturnItem.Disposition` (new `SaleReturnDisposition` enum column, default `Resellable`), `InventoryStock.DamagedQuantity`, `QuarantinedQuantity`, `WrittenOffQuantity`, `DamagedCostValue`, `QuarantinedCostValue`, `WrittenOffCostValue`
- Indexes: `(SupplierId, BillNumber) WHERE State != 'Voided'` on `supplier_bills`; `(SupplierBillId, LineNumber)` on `supplier_bill_line_items`; `(SupplierId, OccurredAt)` on `supplier_ledgers`; `(PurchaseReturnId, LineNumber)` on `purchase_return_line_items`

**No backfill.** There are no existing bills, payments, or purchase returns to migrate. The `SaleReturnItem.Disposition` column defaults to `Resellable`, preserving all existing sale-return behavior - Phase B tests must remain green without modification (aside from the migration adding a column).

### Migration 2 - `C4_StockDispositionColumns`

**Actually merged into Migration 1** - the `InventoryStock` columns are small enough that splitting them adds a migration without adding reviewability. Migration 1 covers both. This entry exists to document the intent: **if** a future reviewer prefers them separate, split here and in Migration 1's index/enum block.

### Migration 3 - `C4_ApprovalTokenGeneralization`

**Destructive step, guarded:**

1. Rename table `manager_approval_tokens` -> `approval_tokens`.
2. Add column `Purpose` (`character varying(50)`, non-null with default `'SaleDiscount'` for the backfill).
3. Add column `ReferenceEntityType` (`character varying(50)`, nullable).
4. Add column `ReferenceEntityId` (`uuid`, nullable).
5. Backfill: `UPDATE approval_tokens SET Purpose = 'SaleDiscount', ReferenceEntityType = 'Sale', ReferenceEntityId = "SaleId" WHERE "SaleId" IS NOT NULL;`
6. For any token with `SaleId IS NULL` (unconsumed or abandoned pre-existing), backfill `ReferenceEntityType = 'Sale'` and leave `ReferenceEntityId` null (it is null until consumption, same as the current `SaleId` semantics).
7. Drop `SaleId` column.
8. Drop old index `IX_manager_approval_tokens_SaleId` (the filtered unique on `SaleId`).

**This migration touches production data.** Before applying: full backup (per C4 §11 stop conditions - data-retaining recovery). The migration is reversible in principle (`Down()` restores `SaleId` from `ReferenceEntityId WHERE ReferenceEntityType = 'Sale'` and reverts the table name), but the `Up()` is the tested path.

### Migration 4 - `C4_ApprovalTokenActiveUniqueIndex`

Add filtered unique index `(ReferenceEntityType, ReferenceEntityId) WHERE ReferenceEntityId IS NOT NULL AND ConsumedAt IS NULL` on `approval_tokens`. This is the "one active approval per reference entity" invariant, replacing the dropped `SaleId` filter.

**Why a separate migration from Migration 3:** index-only change, independently revertible, and the two together form a coherent "old index out, new index in" reviewable unit. Per the pattern in the ADR 002 amendments where index changes were their own commit.

### Migration 5 - `C4_MovementTypeExtensions` (if needed)

`MovementType` is an enum stored as `int` (default EF enum mapping). Adding values does **not** require a migration - it is a code-only change. **However,** if the existing config stores `MovementType` as a string (check `InventoryLedgerConfiguration` - the ADR does not assume), then this migration adds the four new strings. Phase C discovery confirmed `MovementType` is used as an enum in `InventoryLedger.cs`; the config was not inspected. If it is stored as `integer`, this migration is unnecessary and `MovementType` extension is a code-only commit.

**Decision: inspect `InventoryLedgerConfiguration` at implementation time. If `MovementType` is `int`-stored, no migration; if string-stored, add strings. Document the choice in the phase closure doc, not here.**

### Forward/rollback sequence

Per C4 §11 stop conditions, no migration is applied without backup. Sequence:

1. Backup `boutiquepos_c1`.
2. Apply Migration 1. Verify `dotnet ef database update` succeeds, run Phase A/B/C tests.
3. Apply Migration 3. Verify `CompleteSaleManagerApprovalTests` still green and all 9 Phase B tests still green.
4. Apply Migration 4. Verify one-active-token invariant test.
5. Apply Migration 5 (if needed). Verify `InventoryLedger` movements still resolve.

Any failure at any step: rollback to backup, investigate, log blocker, do not proceed to handlers.

---

## §19 - Test plan

Grouped by concern. Every test uses the real `boutiquepos_c1` Postgres database, not an in-memory provider - matching the Phase A/B test convention. Test class naming follows the `<Handler>_<Concern>Tests` pattern.

### Match tests (`PostSupplierBill_CostLayerTests`)

1. Clean match: PO -> GR -> bill with zero variance -> `Matched`, bill transitions to `Posted`, `SupplierLedger` has one `BillPosted` row.
2. Quantity variance: bill 10, GR received 8 -> `DiscrepancyPendingApproval` -> approve with token -> `DiscrepancyApproved` -> bill posts.
3. Price variance: bill at 66.00, GR at 60.00 -> same transition chain.
4. Both variances on same line -> single approval covers both (§7).
5. Bill without GR (PO-less direct purchase): line is `Matched` with `MatchedGoodsReceiptLineItemId = null`, `SupplierLedger` has `BillPosted` row, `InventoryStock.QuantityOnHand` unchanged.
6. GR without bill: `GoodsReceipt_Create` posts stock as before, no `SupplierLedger` row - confirming unbilled obligation is trackable via GR record but not yet payable. (This is a regression test - unchanged from Phase 9 behavior. Not new code.)
7. Duplicate bill: post bill A (Supplier X, number 42), attempt bill B (Supplier X, number 42) -> rejected by unique index. No second `SupplierLedger` row.
8. Duplicate GR billing (aggregate check): GR line received 10; bill A bills 4 -> posted; bill B bills 7 -> rejected (4+7>10); bill B' retries with 6 -> succeeds (4+6=10).
9. Partial bill across multiple GRs: GR line received 10 at GR1; bill line 1 matches 6 units; bill line 2 matches 4 units on the same GR line (allowed, Shape 1 with per-line match) -> both `Matched`, aggregate is 10, `SupplierLedger` has `BillPosted` for the whole bill.
10. Concurrent bill posts against same GR line: two tasks both bill 6 of a 10-unit GR -> one succeeds, one blocks on `FOR UPDATE` and re-reads aggregate, fails with `Conflict`. No lost update.
11. Bill post failure recovery: post handler fails midway (simulated via token consumption error), entire transaction rolls back, bill remains `Draft`, no `SupplierLedger` rows, no `goods_receipt_line_items` lock left held.

### Discrepancy approval tests (`ApproveSupplierBillDiscrepancyTests`)

12. Approve discrepancy with valid `ApprovalToken` (Purpose=BillDiscrepancy, valid payload hash, unexpired) -> `DiscrepancyApproved`, line is postable.

13. Reject discrepancy with valid token OR operator decision -> `DiscrepancyRejected`, line not postable.

14. Expired token -> rejected with `TokenExpired`, no state change.

15. Wrong purpose token (SaleDiscount applied to a bill discrepancy) -> rejected with `PurposeMismatch`. Also confirm the payload-hash check is purpose-prefixed: a sale-discount canonical payload will not match a `BillDiscrepancy|`-prefixed hash even if the bytes coincide.

16. Payload mutation: approve quantity 8-vs-10, then attempt to consume the token with 7-vs-10 -> rejected with `PayloadMismatch`, no state change.

17. Replay: consume token successfully, attempt to consume again -> rejected with `AlreadyConsumed`. One-active-token index enforces the new token issuance case.

### Purchase return tests (`PurchaseReturn_CostTests`)

18. Traceable cost (tier 1): return 2 units from GR line with `ActualCostPrice = 60.00` -> `IsEstimated = false`, `UnitCost = 60.00`, `SupplierLedger` has `PurchaseReturnCredit` row with `-120.00`.

19. Untraceable cost, `AverageCost` present (tier 2): return 2 units with no GR link, `InventoryStock.AverageCost = 62.00` -> `IsEstimated = true`, `EstimatedReason = "Original receipt cost untraceable; estimated from current AverageCost"`, `UnitCost = 62.00`.

20. Untraceable cost, `AverageCost` null (tier 3): return 2 units with no GR link, `AverageCost = null` -> `IsEstimated = true`, `EstimatedReason = "No traceable cost; zero recorded for audit"`, `UnitCost = 0.00`.

21. Purchase return reduces stock: `InventoryStock.QuantityOnHand` decremented, `InventoryLedger` row with `MovementType = PurchaseReturn` and `CostDelta = -120.00`, Phase A invariant preserved (ledger sum matches `TotalCostValue`).

22. Void purchase return: compensating `InventoryLedger` row, `QuantityOnHand` restored, `SupplierLedger` `Adjustment` row with `+120.00`, `rowsAffected == 1` contract holds.

### AP payment tests (`SupplierPayment_LedgerTests`)

23. Full payment: bill for 330.00, payment for 330.00 -> `PaymentPosted` row `-330.00`, `PaymentAllocated` row `0.00` with `ReferenceId = billId`, bill state `Paid`, supplier balance 0.

24. Partial payment: bill for 330.00, payment for 100.00 -> `PaymentPosted` `-100.00`, `PaymentAllocated` `0.00`, bill state `PartiallyPaid`, supplier balance 230.00.

25. Multi-bill allocation: two bills 200.00 + 130.00 = 330.00, one payment for 330.00 allocated across both -> two `PaymentAllocated` rows, both bills `Paid`, supplier balance 0.

26. Unapplied payment: bill for 200.00, payment for 300.00 with only 200.00 allocated -> `PaymentPosted` `-300.00`, `PaymentAllocated` `0.00`, bill `Paid`, supplier balance `-100.00` (credit balance - negative payable, correct).

27. Payment reversal: authorized `Purpose = Reversal` token reverses a `PaymentPosted` row -> compensating `Adjustment` row `+Amount`, bill state moves back to `PartiallyPaid` or `Posted`, supplier balance restored. **Balance derivation from `SUM(AmountDelta)` still correct.**

28. Concurrent payments on same supplier: two payment posts both succeed (no false conflict - they are independent), `SUM(AmountDelta)` equals `-200.00` if each was 100.00 against two 200.00 bills, no lost update.

### Damaged stock tests (`DamagedStock_DispositionTests`)

29. Damaged sale return: Phase B `ProcessReturn` with `SaleReturnItem.Disposition = Damaged` -> `QuantityOnHand` unchanged, `DamagedQuantity` +1, `DamagedCostValue` + `AverageCost`, `InventoryLedger` `DamagedStock` row.

30. Quarantine sale return: same but `QuarantinedQuantity`, reason string correct.

31. Resellable sale return (regression): Phase B behavior unchanged, `QuantityOnHand` increments, no damaged columns touched.

32. Promotion `Damaged -> Resellable` with valid token: `DamagedQuantity` -1, `QuantityOnHand` +1, `InventoryLedger` `Reinstatement` row, `DamagedCostValue` and `TotalCostValue` both adjust correctly, values sum invariant holds.

33. Promotion without token: rejected with `ApprovalRequired`, no change.

34. Write-off `Damaged -> WrittenOff`: `DamagedQuantity` -1, `WrittenOffQuantity` +1, `InventoryLedger` `WriteOff` row. `SupplierLedger` untouched.

35. Write-off does not touch supplier: explicit assertion that `SupplierLedger` row count for supplier is unchanged.

36. Attempt to promote `WrittenOff -> Resellable`: rejected with `InvalidTransition`, no change. Written-off is terminal.

37. `QuantityOnHand` invariant: sellable-stock sale attempts on a variant with only damaged stock fail with insufficient quantity. This is the §8 invariant test.

### Approval token tests (`ApprovalToken_PurposeTests`)

38. Legacy sale token still works: C3 behavior unchanged for `Purpose = SaleDiscount`. `CompleteSaleManagerApprovalTests` still green (with property rename).

39. Purpose-prefixed hash: hash of `"SaleDiscount|" + payload` != hash of `"BillDiscrepancy|" + payload` for identical payload bytes. This is the §6 invariant test.

40. Cross-purpose consumption: attempt to use `Purpose = SaleDiscount` token on `BillDiscrepancy` consumption -> rejected.

41. Expiry: 60s + 1s elapsed token -> rejected. 60s - 1s elapsed -> accepted. (Timing margins per Phase B - use §10s buffer to avoid flakes.)

42. Single-use: consume, then attempt consume again -> rejected with `AlreadyConsumed`, `rowsAffected = 0` on second update.

43. One-active-token index: issue token A for `ReferenceEntityId = X`, do not consume, issue token B for same X -> rejected by unique index. Consume token A, issue token B -> succeeds.

### Invariant tests (`PhaseC_InvariantTests`)

44. `SUM(SupplierLedger.AmountDelta)` per supplier equals computed payable. Run after every test scenario that writes to `SupplierLedger`; this is a per-test assertion, not a standalone test.

45. `InventoryStock.QuantityOnHand` excludes damaged/quarantined/written-off. Standalone test: write all four quantities, assert sellable-stock operations only see `QuantityOnHand`.

46. Total inventory value = `TotalCostValue + DamagedCostValue + QuarantinedCostValue + WrittenOffCostValue` (NULL treated as 0). Standalone invariant test.

47. Phase A regression: `SUM(InventoryLedger.CostDelta)` per variant equals `InventoryStock.TotalCostValue` after every test that touches stock. Per-test assertion.

48. Phase B regression: `RefundReservation` behavior unchanged. All 9 Phase B tests still green without modification.

### Golden-day reconciliation (`GoldenDay_PhaseCTests`)

49. Full golden-day fixture from C4 §14: opening stock 10 at cost 60.00; receive 5 at cost 66.00; matched bill 330.00; pay supplier 100.00 cash; start cash float 500.00; sell 3 at net 100.00 each + 18% tax (354.00); return one resellable, refund 118.00 cash; collect old due 30.00 cash. **Expected Phase C contributions:** stock value 806.00, supplier due 230.00 (`BillPosted +330 - PaymentPosted -100 = +230`), damaged stock 0 (the return was resellable in this fixture). Assert every Phase C column and every `SupplierLedger` row against the expected values.

50. Damaged variant of golden-day: modify the fixture so the returned unit is `Damaged` instead of `Resellable`. Expected: `QuantityOnHand` is 12 instead of 13, `DamagedQuantity` is 1, `DamagedCostValue` = 62.00, damaged stock is 62.00, `TotalCostValue` reflects only sellable units. **Supplier due unchanged** (return is customer-side, not supplier-side).

---

## §20 - Closure criteria

Phase C is closed (not just "Implemented-Unverified") only when:

1. **All tests in §19 pass** - 50 tests plus Phase A/B regressions. Not-run is not pass.
2. **Golden-day fixture reconciles** - stock value 806.00, supplier due 230.00, customer due 20.00, cash 466.00, net revenue 200.00, tax 36.00, margin 76.00 (per C4 §14 expected values). Phase C contributions (supplier due, AP ledger rows, damaged stock separation) reconcile to persisted facts.
3. **`SupplierLedger` sums per supplier match golden-day expected payables** - query assertion, not arithmetic in the test.
4. **`InventoryStock.QuantityOnHand` invariant holds** - excludes damaged/quarantined/written-off across all fixture variants.
5. **Phase A regression clean** - `InventoryLedger` cost deltas sum to `TotalCostValue` for all fixture variants.
6. **Phase B regression clean** - all 9 existing refund reservation tests green without modification.
7. **`CompleteSaleManagerApprovalTests` green after token generalization** - the C3 acceptance evidence is preserved, not weakened.
8. **Build green** - no new warnings beyond the accepted list (NU1903, CS8600/CS8602, EF1003 in `ProcessReturn_Handler.cs:144`, xUnit2010 in `Dcore2ConcurrencyTests.cs`). If a new warning appears in Phase C code, it is fixed before closure, not deferred.
9. **Phase C closure doc written** - `docs/c4/C4_PHASE_C_CLOSURE.md`, mirroring Phase A/B closure format.
10. **No high-impact balance discrepancies** - any ledger/report mismatch blocks closure until resolved or explicitly accepted with reason and owner.

If any of 1-10 is unmet at Phase C review, status is `Implemented-Unverified`, not `Complete`.

---

## Consequences

### What Phase C delivers

- Supplier bills can be recorded, matched against PO and GR, and posted to the AP ledger.
- Three-way match is structurally enforced: a bill cannot over-bill a GR line, a bill cannot duplicate a supplier bill number, a bill line without a GR is a distinct authorized case.
- Supplier payable balances are derived from SupplierLedger. No denormalized drift.
- Purchase returns are recorded with cost basis traceability (three-tier fallback) and reduce the supplier payable.
- Damaged, quarantined, and written-off stock are represented separately from sellable stock. Sales cannot accidentally sell damaged units. Inventory valuation can show all four states.
- Approval tokens generalize beyond sales. Bill discrepancies, purchase returns, damaged write-offs, and reinstatements all use one mechanism.
- Golden-day fixture can reconcile all of the above against persisted facts.

### What changes in existing code

ManagerApprovalToken -> ApprovalToken rename (section 16). Touches:

- ManagerApprovalToken.cs -> ApprovalToken.cs (entity rename, field additions)
- ManagerApprovalTokenConfiguration.cs -> ApprovalTokenConfiguration.cs (table rename, index changes)
- ManagerApprovalController.cs -> ApprovalController.cs (controller name)
- CompleteSale_Handler.cs - read ReferenceEntityId instead of SaleId, pass Purpose = SaleDiscount, hash input prefixed
- VerifyManagerPin_Handler.cs - issue token with Purpose = SaleDiscount, ReferenceEntityType = Sale
- CompleteSaleManagerApprovalTests.cs - property rename + purpose assertion added. No assertions weakened.
- BoutiqueDbContext.cs - DbSet rename
- Existing C3 migrations remain unchanged as historical migrations. The rename is a new migration (C4_ApprovalTokenGeneralization), not an edit of history.

SaleReturnItem.Disposition added (default Resellable). Touches ProcessReturn_Handler - it must set the disposition from the command; the damaged/quarantine branch is new code, the resellable branch is unchanged. Phase B tests remain green because the default preserves behavior.

MovementType extended with four values (section 11). InventoryLedger accepts them without schema change (if int-stored) or with string values added (if string-stored - Migration 5 conditional). Phase A tests unaffected because no existing movement type is removed or renumbered.

InventoryStock extended with six columns (section 2). InventoryStockConfiguration gains property configurations; no existing columns change. Phase A cost invariants still hold because TotalCostValue remains sellable-only.

### What does NOT change

- Phase A cost model (StockCostLayer, AverageCost, UnitCostSnapshot, sale-time cost capture)
- Phase B refund reservation state machine, sweep, SettleRefund / ResolveUnknownRefund handlers, dual-mode RecordRefund
- InventoryLedger.ReferenceId polymorphic convention (Phase C follows it)
- CompleteSale_Handler transaction shape, rowsAffected == 1 contract, CurrentTransaction guard
- The 60-second approval window, single-use enforcement, payload-hash verification
- [10622] behavior (accepted, not fixed)
- Existing acceptance evidence for C1, C2, C3

### Risks and mitigations

| Risk | Mitigation |
|---|---|
| ApprovalToken migration breaks C3 sale approvals | Backfill before drop; CompleteSaleManagerApprovalTests must green; rollback path documented in Migration 3 |
| Damaged stock columns drift from TotalCostValue | Invariant test 46 + per-test assertion 47; every disposition handler writes both quantity and value under one transaction |
| Over-billing a GR line under concurrency | FOR UPDATE on goods_receipt_line_items + aggregate check + rowsAffected == 1 contract (three layers) |
| Supplier balance drift | SUM(AmountDelta) is the only balance source; no PayableBalance column; invariant test 44 on every write |
| Purchase return estimated cost hides real loss | IsEstimated + EstimatedReason on the line; reports must distinguish (test 19/20); three-tier fallback is documented, not silent |
| Phase C scope creep into Phase D (credit limits) | ADR explicitly defers DEC-06 customer-credit to Phase D; Phase C scope is supplier-side only |

### Rollback

Database: restore from backup before Migration 3 if any of Migrations 1-4 fail. Migration 3 (ApprovalToken rename) is the only destructive step; its Down() is tested. Migration 1, 4, 5 are additive and independently revertible via dotnet ef migrations remove before any production write.

Code: Phase C handlers are separate commits. Rollback to a pre-handler commit restores the Phase A/B codebase. The ApprovalToken rename, if reverted, requires a data migration (down) that restores SaleId from ReferenceEntityId where ReferenceEntityType = Sale.

---

## Alternatives considered

| Decision | Chosen | Alternatives rejected | Reason |
|---|---|---|---|
| AP ledger shape (section 1) | Full SupplierLedger entity | Balance on SupplierBill; separate SupplierBillAllocation table | Ledger symmetry with Phase A; allocations need rows; aging queries simpler |
| Damaged stock shape (section 2) | 6 columns on InventoryStock | Separate StockDisposition entity; location/batch tracking | Maintainer declined WMS; four dispositions is complete; queries are simple |
| Match shape (section 3) | Match state on SupplierBillLineItem (Shape 1) | N:M SupplierBillLineMatch table (Shape 2) | Per-line partial matching (DEC-05); no independent lifecycle for match rows; simpler FOR UPDATE |
| Purchase return cost (section 4) | 3-tier fallback with IsEstimated | Block; always 0.00 | Blocking prevents legitimate returns; 0.00 misleads reports |
| Supplier balance (section 5) | Derive from ledger | Denormalize PayableBalance on Supplier | Single source of truth; Phase A precedent; scaling path is materialized view |
| Approval tokens (section 16) | Generalize to ApprovalToken with Purpose + polymorphic reference | Parallel OperationApprovalToken (B); N nullable FKs on existing entity (A); separate table per purpose (D) | One mechanism, one migration, reusable; avoids growing FK hairball |
| Discrepancy tolerance (section 12) | 0 by default, approval required on any variance | Accept small variances silently; TBD config | DEC-05 explicit; discrepancies require review |
| GR billed quantity tracking (Constraint) | Derive via aggregate query at match time | Denormalized BilledQuantity on GoodsReceiptLineItem | Phase A precedent; scaling via materialized view, not column |
| Movement type extension (section 11) | Add 4 values | Add 8 (one per disposition transition); add none | Smallest set that covers Phase C needs; quarantine uses DamagedStock with reason |

---

## Schema changes summary

### New tables

| Table | Entity | Notes |
|---|---|---|
| supplier_bills | SupplierBill | See section 10 |
| supplier_bill_line_items | SupplierBillLineItem | See section 10, carries match state |
| supplier_payments | SupplierPayment | See section 10 |
| purchase_returns | PurchaseReturn | See section 10 |
| purchase_return_line_items | PurchaseReturnLineItem | See section 10 |
| supplier_ledgers | SupplierLedger | See section 10, polymorphic ReferenceId |
| approval_tokens | ApprovalToken | Renamed from manager_approval_tokens, generalized |

### Modified tables

| Table | Change |
|---|---|
| inventory_stocks | Add DamagedQuantity, QuarantinedQuantity, WrittenOffQuantity (numeric(18,3), default 0) and DamagedCostValue, QuarantinedCostValue, WrittenOffCostValue (numeric(18,2), nullable) |
| sale_return_items | Add Disposition (string enum, default Resellable) |
| approval_tokens | Add Purpose, ReferenceEntityType, ReferenceEntityId; drop SaleId; replace unique index |

### New enums

- SupplierBillState
- SupplierBillLineMatchState
- PurchaseReturnState
- SupplierLedgerMovementType
- ApprovalPurpose
- SaleReturnDisposition

### Extended enums

- MovementType + PurchaseReturn, DamagedStock, WriteOff, Reinstatement

### Indexes

- (supplier_id, bill_number) WHERE state != Voided on supplier_bills - prevents duplicate non-void bills
- (supplier_bill_id, line_number) on supplier_bill_line_items - structural uniqueness
- (supplier_id, occurred_at) on supplier_ledgers - age and drill-down query support
- (purchase_return_id, line_number) on purchase_return_line_items - structural uniqueness
- (reference_entity_type, reference_entity_id) WHERE reference_entity_id IS NOT NULL AND consumed_at IS NULL on approval_tokens - one active approval per entity

### Removed indexes

- IX_manager_approval_tokens_SaleId (filtered unique on SaleId) - replaced by the approval-token active-unique above

### No backfill required

Except for the ApprovalToken migration (Migration 3 in section 18), no backfill is required. There are no existing bills, payments, purchase returns, or supplier ledger entries to migrate. SaleReturnItem.Disposition defaults to Resellable. InventoryStock disposition columns default to 0 / NULL. MovementType extension is additive.

---

## End of ADR 003

This ADR is the design basis for Phase C. Implementation follows the commit pattern established in Phase B:

1. ADR 003 (this document) - one commit
2. Schema foundation (C4_SupplierBillFoundation migration) - one commit
3. ApprovalToken generalization (Migrations 3 + 4) - one commit
4. Match handler + tests - one commit
5. Discrepancy approval handler + tests - one commit
6. Purchase return handler + tests - one commit
7. Supplier payment handler + tests - one commit
8. Damaged stock handlers + tests - one commit
9. Golden-day fixture + reconciliation - one commit
10. Phase C closure doc - one commit

No production code is written before this ADR is reviewed and accepted. Amendments follow ADR 002 pattern: append Amendment N sections, do not edit prior text. Corrections discovered during implementation are recorded as amendments, not silent fixes.

