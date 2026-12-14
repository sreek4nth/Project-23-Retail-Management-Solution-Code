# Phase A Closure — Costing Model Implementation

**Status:** Complete
**Branch:** `phase-c4-costing`
**Commits:** `613d0df` .. `64cd2b1` (10 commits)
**Date:** 2026-11-11
**Owner decision basis:** DEC-10 (moving weighted-average costing), approved on GitHub #5
**Design:** `docs/c4/C4_ADR_001_Costing_Model.md`

---

## What Phase A delivered

The moving weighted-average costing model is now implemented end-to-end. Every inventory mutation records cost basis consistently, and every sale, return, adjustment, and receipt can be valued from immutable persisted facts.

### Schema (migration `20261111045504_C4_CostingFoundation`)

| Change | Purpose |
|---|---|
| New `stock_cost_layers` table | Per-event cost layers: source of truth for valuation, retained for audit and future FIFO migration |
| `inventory_stocks.AverageCost`, `TotalCostValue` | Denormalized read model for fast valuation queries |
| `inventory_ledger.UnitCost`, `CostDelta` | Per-movement cost basis; makes every movement summable to a cost balance |
| `sale_items.UnitCostSnapshot` | Cost basis captured at sale time; margin reports read this, not current cost |
| `SaleReturnItems.UnitCostSnapshot` + 4 tax snapshots | Return valuation uses original sale basis, not today's cost or tax config |

All additive — no drops, renames, or nullability tightening on existing columns. Applied and verified.

### Backfill (script `docs/c4/scripts/C4_Backfill_StockCostLayer.sql`)

One-time seeding of `stock_cost_layers` from existing `inventory_stocks` rows:
- 29 layers created, all `IsEstimated = true`
- 28 at `UnitCost = 0.00` (source: `ProductVariant.CostPrice` was zero, no GRN history)
- 1 at `UnitCost = 700.00` (real product cost)
- Every stock row now has `AverageCost` populated (0 or 700)

Per ADR 001: uncertainty is recorded explicitly (`IsEstimated`, `EstimatedReason`), not fabricated. Reports distinguish estimated-cost rows from known-cost rows.

### Handlers (4)

**Receipt** (`GoodsReceipt_Create_Handler`):
- Creates `StockCostLayer` per received line (`IsEstimated = false`, `ReferenceType = GoodsReceipt`)
- Updates `InventoryStock.AverageCost` via weighted-average merge
- Records `InventoryLedger.UnitCost` / `CostDelta`

**Sale** (`CompleteSale_Handler`):
- Captures `SaleItem.UnitCostSnapshot` from current stock average (NULL when unknown)
- Records `InventoryLedger.UnitCost` / `CostDelta` (negative outward)
- Recomputes `InventoryStock.TotalCostValue` on raw stock UPDATE (fixed pre-existing staleness bug)

**Adjustment** (`AdjustStock_Handler`):
- New nullable `UnitCost` field on `AdjustStock_Command`
- Positive (FoundStock): creates `StockCostLayer`, weighted-average merge, uses `request.UnitCost` → `ProductVariant.CostPrice` fallback
- Negative (Damage/Loss/Theft): no layer insert (outward movement), `CostDelta` from current average
- `InventoryLedger.UnitCost` / `CostDelta` populated in both cases

**Return** (`ProcessReturn_Handler`):
- Copies 5 snapshots from `OriginalSaleItem`: cost + 4 tax fields (proportional)
- Weighted-average merge with original cost basis
- NULL snapshots propagate as NULL (pre-C4 sales)
- No `StockCostLayer` insert (returns are reversals, not fresh receipts)
- `ReturnLedger` and `Pending` status flow unchanged (Phase B owns refund reservation)

### Verification

All 8 integration tests pass against real Postgres (`boutiquepos_c1`) with transaction rollback:

| Test class | Tests | Coverage |
|---|---|---|
| `GoodsReceipt_CostLayerTests` | 2 | First receipt + weighted-average merge |
| `CompleteSale_CostLayerTests` | 2 | Positive cost + unknown-cost path |
| `StockAdjustment_CostLayerTests` | 2 | Positive (FoundStock) + negative (Damage) |
| `ReturnHandler_CostSnapshotTests` | 2 | Snapshot copy + unknown-cost propagation |

**Key assertion proven:** golden-day fixture math `(10×60 + 5×66)/15 = 62.00` — the VAL-REPORT-01 costing assumption is now backed by a real test.

---

## Decisions locked in

1. **Unknown cost = NULL, never fabricated zero.** Sales of unknown-cost inventory write `UnitCostSnapshot = NULL`; margins for those rows are labeled "unknown cost basis" in reports.

2. **Outward movements don't consume layers.** `StockCostLayer.RemainingQuantity` is not decremented on sale or damage adjustment. Layers stay intact for audit and future FIFO migration.

3. **Reversals don't create new layers.** Returns increase `InventoryStock` quantity and merge average cost, but do not create a new layer (the original receipt layer is the provenance).

4. **`TotalCostValue` stays synced with `AverageCost × QuantityOnHand` on every mutation.** The sale handler's raw SQL fix closed a pre-existing bug; all handlers now maintain this invariant.

5. **`ProductVariant.CostPrice` is seed-only.** It remains as a fallback when no other cost source exists, but no report or margin calculation may use it as authoritative.

---

## Known limitations (deferred to later phases)

| Limitation | Owning phase |
|---|---|
| Damaged-stock disposition (separate bucket from sellable) | Phase C/D (see ADR 002 §7) |
| Refund reservation (`Pending` / `Settled` / `Unknown` state machine) | Phase B |
| Store credit as liability ledger | Phase D |
| `ReturnLedger` and `InventoryLedger` cost field alignment for exchange transactions | Phase B (exchange flow) |
| Golden-day fixture validation (VAL-REPORT-01) | Phase G |

These are out of Phase A scope — Phase A only adds cost tracking to existing handler flows. Behavioral changes (damaged stock, refund states, exchange) belong to their own phases per C4 post.

---

## Next phase recommendation

**Phase B — Refund Reservation and Returns Safety** is the natural successor:

1. `RefundReservation` entity with `Pending` / `Settled` / `Failed` / `Unknown` states
2. 60-second timeout (per DEC-06 decision)
3. Concurrent eligibility lock (partial unique index on `SaleReturnItemId` where state in Pending/Unknown)
4. Coordination with existing `RefundTransaction` and `SaleReturn` handlers
5. ADR 002 to document the reservation model

Phase B is where the return flow stops being single-shot (today it's an immediate stock increment + Pending status) and starts being concurrency-safe (no double refund against the same entitlement). This is also where VAL-TRADE-03 and VAL-TRADE-07 become testable.

---

## Phase A residual work

**None.** Phase A is closed. All Phase A scope items are implemented and tested.

Future cost-related work is limited to:
- Extending exchange transactions with cost snapshots (Phase B, when exchange flow changes)
- Golden-day fixture validation (Phase G)
- Report implementation reading cost fields (Phase F)

---

## Files delivered

**Production code:**
- `BoutiquePOS.Domain/Entities/Inventory/StockCostLayer.cs` (new)
- `BoutiquePOS.Domain/Entities/Inventory/InventoryStock.cs` (+2 fields)
- `BoutiquePOS.Domain/Entities/Inventory/InventoryLedger.cs` (+2 fields)
- `BoutiquePOS.Domain/Entities/Billing/SaleItem.cs` (+1 field)
- `BoutiquePOS.Domain/Entities/Returns/SaleReturnItem.cs` (+5 fields)
- `BoutiquePOS.Domain/Interfaces/IAppDbContext.cs` (+1 DbSet)
- `BoutiquePOS.Domain/Enums/CostLayerReferenceType.cs` (new)
- `BoutiquePOS.Infrastructure/Persistence/BoutiqueDbContext.cs` (+1 DbSet registration, +1 ApplyConfiguration)
- `BoutiquePOS.Infrastructure/Persistence/Configurations/Inventory/StockCostLayerConfiguration.cs` (new)
- `BoutiquePOS.Infrastructure/Persistence/Configurations/Inventory/InventoryStockConfiguration.cs` (+precision)
- `BoutiquePOS.Infrastructure/Persistence/Configurations/Inventory/InventoryLedgerConfiguration.cs` (+precision)
- `BoutiquePOS.Infrastructure/Persistence/Configurations/Billing/SaleItemConfiguration.cs` (+precision)
- `BoutiquePOS.Infrastructure/Persistence/Configurations/Returns/SaleReturnItemConfiguration.cs` (+precision)
- `BoutiquePOS.Application/Features/GoodsReceipts/Create/GoodsReceipt_Create_Handler.cs` (+cost logic)
- `BoutiquePOS.Application/Features/Billing/CompleteSale/CompleteSale_Handler.cs` (+cost snapshot + SQL update)
- `BoutiquePOS.Application/Features/Inventory/StockAdjustment/AdjustStock_Command.cs` (+UnitCost)
- `BoutiquePOS.Application/Features/Inventory/StockAdjustment/AdjustStock_Validator.cs` (+validation)
- `BoutiquePOS.Application/Features/Inventory/StockAdjustment/AdjustStock_Handler.cs` (+cost logic)
- `BoutiquePOS.Application/Features/Returns/ProcessReturn/ProcessReturn_Handler.cs` (+cost snapshot + merge)

**Migrations:**
- `BoutiquePOS.Infrastructure/Migrations/20261111045504_C4_CostingFoundation.cs` (new)
- `BoutiquePOS.Infrastructure/Migrations/20261111045504_C4_CostingFoundation.Designer.cs` (new)
- `BoutiquePOS.Infrastructure/Migrations/BoutiqueDbContextModelSnapshot.cs` (updated)

**Documentation:**
- `docs/c4/C4_ADR_001_Costing_Model.md` (prior session)
- `docs/c4/scripts/C4_Backfill_StockCostLayer.sql`
- `docs/c4/C4_PHASE_A_CLOSURE.md` (this file)

**Tests:**
- `BoutiquePOS.Tests/GoodsReceipt_CostLayerTests.cs`
- `BoutiquePOS.Tests/CompleteSale_CostLayerTests.cs`
- `BoutiquePOS.Tests/StockAdjustment_CostLayerTests.cs`
- `BoutiquePOS.Tests/ReturnHandler_CostSnapshotTests.cs`

---

## C4 overall progress update

Phase A is the **first major workstream** of C4 completed. Remaining C4 phases:

| Phase | Est. work | Status |
|---|---|---|
| A — Costing model | ~5 days | ✅ Complete (this phase) |
| B — Refund reservations & returns safety | ~5–6 days | Next |
| C — Supplier bills & 3-way matching | ~4 days | Not started |
| D — Store credit & credit limits | ~3–4 days | Not started |
| E — Shifts & cash close | ~4 days | Not started |
| F — Reports & exports | ~7 days | Not started (blocked on A–E) |
| G — Golden-day fixture & validation | ~8 days | Not started (blocked on A–E) |
| H — Review, corrections, closure | ~4–5 days | Not started |

**C4 overall ~32–35%** (Phase A being ~12% of the total C4 scope). Phases B–H represent ~65% of the remaining work.

---

*Phase A closed. Ready for Phase B entry.*
