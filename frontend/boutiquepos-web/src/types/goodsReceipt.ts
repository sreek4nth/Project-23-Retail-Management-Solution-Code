import type { PurchaseOrderStatus } from './purchaseOrder';

// ─── Line item input (used in create request) ───────────────────────────────

export interface GoodsReceiptLineItemInput {
  purchaseOrderLineItemId: string;
  receivedQuantity: number;
  freeQuantity?: number;   // W3 slice 3: free units (needs the free-goods costing rule)
  actualCostPrice: number;
  qualityRemarks?: string;
}

// ─── Create request ──────────────────────────────────────────────────────────

export interface GoodsReceiptFormData {
  receivedDate: string; // yyyy-MM-dd
  remarks?: string;
  // W3 slice 1 (GAP-W2-009): shop or godown receiving the goods; omitted = the main place.
  receivingKind?: 'Shop' | 'Godown';
  receivingLocationId?: string;
  lineItems: GoodsReceiptLineItemInput[];
}

// ─── Create response ─────────────────────────────────────────────────────────

export interface GoodsReceiptLineResult {
  purchaseOrderLineItemId: string;
  productVariantId: string;
  receivedQuantity: number;
  actualCostPrice: number;
  updatedQuantityOnHand: number;
}

export interface GoodsReceiptCreateResult {
  goodsReceiptId: string;
  receiptNumber: string;
  purchaseOrderId: string;
  poNumber: string;
  purchaseOrderStatusAfterReceipt: PurchaseOrderStatus;
  receivedDate: string;
  lineItems: GoodsReceiptLineResult[];
  createdAt: string;
  receivingKind?: string | null;
  receivingLabel?: string | null;
  isReplay?: boolean;
}

// ─── List item (from GET /api/purchase-orders/:id/goods-receipts) ─────────────

export interface GoodsReceiptListItem {
  goodsReceiptId: string;
  receiptNumber: string;
  receivedDate: string;
  remarks?: string;
  lineItemCount: number;
  totalReceivedQuantity: number;
  createdAt: string;
}

// ─── Detail (from GET /api/goods-receipts/:id) ─────────────────────────────────

export interface GoodsReceiptLineItemDetail {
  goodsReceiptLineItemId: string;
  purchaseOrderLineItemId: string;
  productVariantId: string;
  sku: string;
  receivedQuantity: number;
  freeQuantity?: number;   // W3 slice 3
  actualCostPrice: number;
  qualityRemarks?: string;
}

export interface GoodsReceiptDetail {
  goodsReceiptId: string;
  receiptNumber: string;
  purchaseOrderId: string;
  poNumber: string;
  receivedDate: string;
  remarks?: string;
  lineItems: GoodsReceiptLineItemDetail[];
  createdAt: string;
  receivingKind?: string | null;
  receivingLabel?: string | null;
}
