-- C4 Backfill: StockCostLayer for existing inventory stock
--
-- Purpose: Seed StockCostLayer entries for pre-existing InventoryStock rows
--          that predate the C4 costing foundation.
--
-- Policy (per docs/c4/C4_ADR_001_Costing_Model.md):
--   - One OpeningBalance layer per InventoryStock row with QuantityOnHand > 0
--   - UnitCost sourced from ProductVariant.CostPrice
--   - Always marked IsEstimated = true (never claim known cost for backfill)
--   - If CostPrice is zero/missing, EstimatedReason documents the uncertainty
--   - AverageCost/TotalCostValue filled only where NULL (never overwrites
--     a manually-corrected value)
--
-- Idempotent: re-running on a partially-backfilled DB does not duplicate
--             layers (NOT EXISTS guard) and does not overwrite existing
--             AverageCost (IS NULL guard).
--
-- Run on: PostgreSQL 16+, database boutiquepos_c1 (or equivalent).
-- Manual one-time operation; not part of EF migrations (data manipulation
-- must not live in schema migrations per Set 04 guardrails).

BEGIN;

INSERT INTO stock_cost_layers (
    "Id", "ProductVariantId", "RemainingQuantity", "UnitCost",
    "ReceivedAt", "ReferenceType", "ReferenceId", "IsEstimated",
    "EstimatedReason", "CreatedAt", "UpdatedAt", "TenantId"
)
SELECT
    gen_random_uuid(),
    s."ProductVariantId",
    s."QuantityOnHand",
    COALESCE(v."CostPrice", 0),
    NOW(),
    'OpeningBalance',
    gen_random_uuid(),
    true,
    CASE
        WHEN COALESCE(v."CostPrice", 0) > 0 THEN
            'C4 backfill: seeded from ProductVariant.CostPrice'
        ELSE
            'C4 backfill: no cost history; ProductVariant.CostPrice was zero. Opening balance is estimated at zero - verify before relying on valuation/margin.'
    END,
    NOW(),
    NULL,
    s."TenantId"
FROM inventory_stocks s
LEFT JOIN "ProductVariants" v ON v."Id" = s."ProductVariantId"
WHERE s."QuantityOnHand" > 0
  AND NOT EXISTS (
      SELECT 1 FROM stock_cost_layers l
      WHERE l."ProductVariantId" = s."ProductVariantId"
        AND l."ReferenceType" = 'OpeningBalance'
  );

UPDATE inventory_stocks s
SET "AverageCost" = l."UnitCost",
    "TotalCostValue" = s."QuantityOnHand" * l."UnitCost"
FROM stock_cost_layers l
WHERE l."ProductVariantId" = s."ProductVariantId"
  AND l."ReferenceType" = 'OpeningBalance'
  AND s."AverageCost" IS NULL;

COMMIT;
