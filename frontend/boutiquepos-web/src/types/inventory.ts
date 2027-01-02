// src/types/inventory.ts
// Phase 8: added supplierId? to AddStockEntryRequest only.
// All other types match exact field names used by existing pages.

export interface AddStockEntryRequest {
  productVariantId: string;
  quantity: number;
  costPrice: number;
  referenceNumber?: string;
  entryDate: string;
  notes?: string;
  supplierId?: string;
  // W1 slice 6c: quantity typed in another unit of the item. The server converts it to the base unit.
  unitId?: string;
  enteredQuantity?: number;
}

export interface AddStockEntryResponse {
  stockEntryId: string;
  productVariantId: string;
  quantity: number;
  costPrice: number;
  referenceNumber?: string;
  entryDate: string;
  updatedQuantityOnHand: number;
  createdAt: string;
  isReplay?: boolean;   // W6-0a: the server returned the first entry for a repeated request
}

export type StockEntryResponse = AddStockEntryResponse;

export type AdjustmentType =
  | 'Damage'
  | 'Loss'
  | 'Theft'
  | 'Correction'
  | 'FoundStock'
  | 'Increase'
  | 'Decrease';

export interface AdjustStockRequest {
  productVariantId: string;
  adjustmentType: AdjustmentType;
  quantityChange: number;
  reason: string;
  notes?: string;
}

export interface AdjustStockResponse {
  adjustmentId: string;
  productVariantId: string;
  adjustmentType: string;
  quantityChange: number;
  updatedQuantityOnHand: number;
  createdAt: string;
}

export type StockAdjustmentRequest = AdjustStockRequest;

export interface CurrentStockItem {
  inventoryStockId: string;
  productVariantId: string;
  productName: string;
  sku: string;
  // ENH-31: category and brand (brand null when the product has none).
  categoryId?: string;
  categoryName?: string;
  brandId?: string | null;
  brandName?: string | null;
  size?: string;
  color?: string;
  material?: string;
  style?: string;
  quantityOnHand: number;
  // W2 slice 3: null when the user may not see cost.
  costPrice: number | null;
  inventoryValue: number | null;
  totalValue: number;
  lastUpdatedAt: string;
}

export type InventoryStockItem = CurrentStockItem;

export interface LowStockItem {
  productVariantId: string;
  productName: string;
  sku: string;
  size?: string;
  color?: string;
  quantityOnHand: number;
  thresholdQuantity: number;
  shortfall: number;
}

export interface LowStockConfig {
  productVariantId: string;
  thresholdQuantity: number;
}

export interface SetLowStockConfigRequest {
  productVariantId: string;
  thresholdQuantity: number;
}

export interface SetLowStockConfigResponse {
  productVariantId: string;
  thresholdQuantity: number;
  updatedAt: string;
}

export interface LedgerEntry {
  ledgerId: string;
  productVariantId: string;
  productName: string;
  sku: string;
  movementType: string;
  referenceId?: string;
  quantityBefore: number;
  quantityChange: number;
  quantityAfter: number;
  reason?: string;
  occurredAt: string;
}

export type InventoryLedgerEntry = LedgerEntry;

export interface ValuationLineItem {
  productVariantId: string;
  productName: string;
  sku: string;
  size?: string;
  color?: string;
  quantityOnHand: number;
  costPrice: number;
  lineValue: number;
}

export interface InventoryValuation {
  totalInventoryValue: number;
  totalValue: number;
  totalSkus: number;
  totalUnits: number;
  generatedAt: string;
  lineItems: ValuationLineItem[];
}