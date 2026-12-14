# C4 ADR 001 — Inventory Costing Model

- **Phase:** C4 (Complete Shop Operations and Reconciliation)
- **Status:** Accepted
- **Decision owner:** Owner (per DEC-10 approval on C4 GitHub #5)
- **Date:** 2026-11-10
- **Supersedes:** none
- **Related decisions:** DEC-09 (rounding/precision), DEC-10 (costing)

## Context

Phase C4 requires every purchase, sale, return, adjustment and report to
operate against a defensible cost basis. Current schema state (verified
against `phase-c3-review-corrections` at 2026-11-10):

| Location | Cost data present? |
|---|---|
| `ProductVariant.CostPrice` | A static, current-only number. Not historical, not per-movement. |
| `PurchaseOrderLineItem.ExpectedCostPrice` | Planned cost. Not the actual cost paid. |
| `GoodsReceiptLineItem.ActualCostPrice` | **Actual cost at receipt. Correct source for inventory cost layers.** |
| `InventoryStock` | Quantity only. No cost. |
| `InventoryLedger` | Quantity movements only. No unit cost, no cost delta. |
| `SaleItem` | Tax fully snapshotted (`GstRate`, `TaxInclusiveSnapshot`, `TaxableAmount`, `GstAmount`). **No cost snapshot.** |
| `SaleReturnItem` | `UnitPrice` captured. **No cost snapshot, no tax snapshot.** |
| Cost layer / weighted average entity | **Absent.** |

Consequences of the current state:

- Sale margin cannot be computed from posted facts. Any margin figure
  derived from `ProductVariant.CostPrice` is retroactive: a later purchase
  silently rewrites yesterday's margin.
- Inventory valuation reports have no source of truth.
- Customer sale returns cannot value the returned unit at the original
  cost (DEC-10 requires "use the original sale-time cost basis, not
  today's selling price").
- Golden-day fixture totals (stock value 806.00, margin 76.00) cannot be
  produced.

DEC-10 confirms moving weighted-average costing with sale-time cost
snapshots as the required model. This ADR specifies how that model is
represented, backfilled and used.

## Decision

Adopt **moving weighted-average costing** with the following shape:

1. **Source of truth:** a new `StockCostLayer` entity. One layer per
   cost-bearing receipt event (opening balance, goods receipt, purchase
   return reversal). Layers carry quantity remaining and unit cost.
2. **Denormalized read model:** `InventoryStock.AverageCost` and
   `InventoryStock.TotalCostValue` — computed from layers on every
   stock-affecting operation, nullable when cost is genuinely unknown.
3. **Movement audit trail:** `InventoryLedger.UnitCost` and
   `InventoryLedger.CostDelta` capture cost consumed/produced per
   movement.
4. **Sale-time cost snapshot:** `SaleItem.UnitCostSnapshot` captured at
   the moment of sale from the current weighted average.
5. **Return-time cost snapshot:** `SaleReturnItem.UnitCostSnapshot`
   copied from `OriginalSaleItem.UnitCostSnapshot` at return time — not
   from current stock. Also add per-line tax snapshots to
   `SaleReturnItem` (`GstRateSnapshot`, `TaxInclusiveSnapshot`,
   `TaxableAmountSnapshot`, `GstAmountSnapshot`) for parity with
   `SaleItem`.
6. **`ProductVariant.CostPrice` role reduced:** remains as a seed value
   for backfill and a fallback default when a new variant has no
   receipt history. **Never** used as an authoritative cost for margin,
   valuation or return refund calculations after C4.

Moving weighted average, not FIFO/LIFO, because:

- DEC-10 explicitly selects moving weighted average.
- The existing codebase carries a simple static cost
  (`ProductVariant.CostPrice`); moving average is the closest faithful
  extension.
- FIFO/LIFO can be introduced later without schema loss — `StockCostLayer`
  retains per-layer history needed for either.

## Schema changes (single additive migration)

**New entity** `StockCostLayer : TenantAwareEntity`:

| Column | Type | Notes |
|---|---|---|
| `ProductVariantId` | Guid | FK |
| `RemainingQuantity` | decimal(18,3) | Consumed as stock leaves |
| `UnitCost` | decimal(18,4) | Cost per unit for this layer |
| `ReceivedAt` | DateTime | UTC |
| `ReferenceType` | enum | OpeningBalance, GoodsReceipt, PurchaseReturnReversal, Adjustment |
| `ReferenceId` | Guid | Document id (GRN, adjustment, etc.) |
| `IsEstimated` | bool | True for opening balance seeded from `ProductVariant.CostPrice` |
| `EstimatedReason` | string? | Free text when `IsEstimated = true` |

**Additions to existing entities:**

| Table | Column | Type | Nullable |
|---|---|---|---|
| `InventoryStock` | `AverageCost` | decimal(18,4) | yes |
| `InventoryStock` | `TotalCostValue` | decimal(18,2) | yes |
| `InventoryLedger` | `UnitCost` | decimal(18,4) | yes |
| `InventoryLedger` | `CostDelta` | decimal(18,2) | yes |
| `SaleItem` | `UnitCostSnapshot` | decimal(18,4) | yes |
| `SaleReturnItem` | `UnitCostSnapshot` | decimal(18,4) | yes |
| `SaleReturnItem` | `GstRateSnapshot` | decimal(5,2) | yes |
| `SaleReturnItem` | `TaxInclusiveSnapshot` | bool | yes |
| `SaleReturnItem` | `TaxableAmountSnapshot` | decimal(18,2) | yes |
| `SaleReturnItem` | `GstAmountSnapshot` | decimal(18,2) | yes |

All additive. No drops, no renames, no nullability tightening on existing
columns. `Up()` must contain only `CreateTable`, `AddColumn` and index
creation. Any other operation is a defect.

## Recomputation rules

Let q_old, v_old be current QuantityOnHand and TotalCostValue before
an inward movement of q_in at unit cost c_in:

    v_new = v_old + q_in * c_in
    q_new = q_old + q_in
    AverageCost = v_new / q_new

On an outward movement of q_out:

    c_out   = AverageCost (current)
    delta   = q_out * c_out
    q_new   = q_old - q_out
    v_new   = v_old - delta
    AverageCost = v_new / q_new   (if q_new > 0)

Rules:

- Inward movements (goods receipt, purchase return reversal, positive
  adjustment) create a StockCostLayer and refresh AverageCost and
  TotalCostValue.
- Outward movements (sale, customer return to supplier, write-off,
  negative adjustment) consume from AverageCost - layers are not
  individually consumed for arithmetic; they are retained for audit and
  future FIFO migration. InventoryLedger.UnitCost records c_out and
  CostDelta records delta.
- Every stock-affecting handler (receipt, sale, return, adjustment)
  must update InventoryStock.AverageCost and TotalCostValue and write
  an InventoryLedger row within the same transaction as the quantity
  change. No separate "update cost" pass.
- Concurrency: a row-level lock on the InventoryStock row for
  (TenantId, ProductVariantId) is required before computing the new
  average. Layer insert also happens under the same lock. This matches
  the pattern already used by C1 posting code - reuse it, do not invent
  a new one.

## Backfill policy (one-time, applied with or after the migration)

1. Opening StockCostLayer for existing stock. For every
   InventoryStock row where QuantityOnHand > 0:
   - If ProductVariant.CostPrice > 0: create a layer with
     RemainingQuantity = QuantityOnHand, UnitCost = CostPrice,
     ReferenceType = OpeningBalance, IsEstimated = true,
     EstimatedReason = "Backfilled from ProductVariant.CostPrice on C4
     costing foundation".
   - If ProductVariant.CostPrice = 0 (or missing): create the layer
     with UnitCost = 0.00, IsEstimated = true,
     EstimatedReason = "ProductVariant.CostPrice was zero/absent".
   - Set InventoryStock.AverageCost and TotalCostValue accordingly.
2. Historical sales. SaleItem.UnitCostSnapshot remains NULL for
   every sale posted before this migration. Historical margin is
   therefore "unknown cost basis" - reports must segregate these rows
   from rows with real cost and label them explicitly. No attempt is
   made to infer or estimate historical cost.
3. Historical returns. Same as above: SaleReturnItem.UnitCostSnapshot
   and tax snapshots remain NULL for returns against pre-C4 sales.
   Reports treat these as unknown.
4. Uncertainty visibility. Estimated opening layers are flagged via
   IsEstimated = true. Reports on inventory valuation should offer an
   "excluding estimated cost" filter for situations where the owner
   wants to see only known-cost positions.

## Report contract

- Inventory valuation as of date D: SUM(StockCostLayer.RemainingQuantity
  * UnitCost) over layers with ReceivedAt <= D, adjusted for outward
  consumption via ledger cost deltas up to D. Both the layer sum and the
  derived TotalCostValue must agree; disagreement is a defect, not a
  silent fact.
- Margin on a sale line: LineTotal - UnitCostSnapshot * Quantity.
  NULL UnitCostSnapshot -> margin is reported as "unknown cost basis"
  for that line.
- Margin on a return line: reverses cost using
  SaleReturnItem.UnitCostSnapshot (which was copied from the original
  sale line at return time).
- Golden day (VAL-REPORT-01): closing stock value 806.00 = 13 units at
  weighted average 62.00 (10 opening @ 60.00 + 5 received @ 66.00 ->
  average 62.00; after 3 sold + 1 returned, quantity 13, average 62.00,
  value 806.00). Margin 76.00 is derivable from the schema above.
  Reports must produce these numbers from posted facts, not by
  re-deriving from ProductVariant.CostPrice.

## Consequences

Positive:

- Sale and return margins become historically accurate and immutable.
- Inventory valuation has a defined source of truth.
- Reports reconcile to posted facts.
- Future FIFO/LIFO migration is possible without data loss
  (StockCostLayer retains layer history).
- ProductVariant.CostPrice becomes a well-defined seed.

Negative / accepted risks:

- Denormalized InventoryStock.AverageCost can drift from
  StockCostLayer if a bug writes one but not the other. Mitigation: a
  scheduled reconciliation query asserts TotalCostValue = SUM(layers)
  and reports drift as a defect.
- Historical sales prior to migration have unknown cost; margin reports
  will label them as such until the historical window rolls out of the
  reporting horizon.
- The migration adds ten columns plus one new table. Row-level
  performance impact on very large InventoryLedger tables should be
  measured against the golden-day fixture and flagged if it degrades.

Out of scope for this ADR:

- FIFO/LIFO. Deferred (possible C5+ ADR).
- Tax recomputation. DEC-09 preserves C1 tax behavior unchanged.
- Cross-currency costing. Single-currency INR per DEC-09.
- Multi-location costing. If multi-location stock arrives later,
  StockCostLayer gains a LocationId column.

## Implementation order

1. This ADR (this commit).
2. Migration C4_CostingFoundation: StockCostLayer + ten column additions.
3. Backfill script (idempotent, operates on boutiquepos_c1).
4. Receipt handler: on GRN post, write layer + refresh stock average +
   write ledger cost fields.
5. Sale handler: capture SaleItem.UnitCostSnapshot from current average;
   consume ledger cost via AverageCost.
6. Return handler: capture SaleReturnItem.UnitCostSnapshot from
   OriginalSaleItem.UnitCostSnapshot; write tax snapshots; consume
   ledger cost via OriginalSaleItem.UnitCostSnapshot.
7. Adjustment handler: same as receipt/issue depending on sign, with
   ReferenceType = Adjustment.
8. Report definitions derive from ledger + snapshot
   (C4_REPORT_DEFINITIONS_AND_EXPORTS.md).
9. Validation runs VAL-REPORT-01, VAL-REPORT-04 against the golden-day
   fixture; both must reconcile to the numbers above.

## References

- C4 GitHub #5, owner decision DEC-10.
- C4 post section 10 (Architecture and technical direction).
- C4 post section 14 VAL-REPORT-01, VAL-REPORT-04.
- Set 02 FD-09 (Reports and reconciliation).
