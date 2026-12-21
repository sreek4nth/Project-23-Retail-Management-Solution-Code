// ─── Status ──────────────────────────────────────────────────────────────────

export type PurchaseOrderStatus = 'Draft' | 'Submitted' | 'Approved' | 'Cancelled' | 'Closed';

// ─── Line item DTO (used in create/update requests) ────────────────────────────

export interface PurchaseOrderLineItemInput {
  productVariantId: string;
  orderedQuantity: number;
  expectedCostPrice: number;
  expectedDeliveryDate?: string; // yyyy-MM-dd
  // W1 slice 6c: quantity typed in another unit of the item (server converts it to the base unit).
  unitId?: string;
  enteredQuantity?: number;
}

// ─── List item (from GET /api/purchase-orders) ─────────────────────────────────

export interface PurchaseOrderListItem {
  purchaseOrderId: string;
  poNumber: string;
  supplierId: string;
  supplierName: string;
  status: PurchaseOrderStatus;
  orderDate: string;
  expectedDeliveryDate?: string;
  totalExpectedCost: number;
  lineItemCount: number;
}

// ─── Detail line item (from GET /api/purchase-orders/:id) ──────────────────────

export interface PurchaseOrderLineItemDetail {
  purchaseOrderLineItemId: string;
  productVariantId: string;
  sku: string;
  orderedQuantity: number;
  receivedQuantity: number;
  pendingQuantity: number;
  expectedCostPrice: number;
  expectedDeliveryDate?: string;
  lineTotal: number;
  // W1 slice 6c: product of the item and the unit the quantity was typed in (null = base unit).
  productId: string;
  enteredUnitCode?: string | null;
  enteredUnitFactor?: number | null;
  enteredQuantity?: number | null;
}

// ─── Detail (from GET /api/purchase-orders/:id) ────────────────────────────────

export interface PurchaseOrderDetail {
  purchaseOrderId: string;
  poNumber: string;
  supplierId: string;
  supplierName: string;
  status: PurchaseOrderStatus;
  orderDate: string;
  expectedDeliveryDate?: string;
  remarks?: string;
  totalExpectedCost: number;
  submittedAt?: string;
  approvedAt?: string;
  cancelledAt?: string;
  cancellationReason?: string;
  closedAt?: string;
  lineItems: PurchaseOrderLineItemDetail[];
}

// ─── Create / Update form data ──────────────────────────────────────────────────

export interface PurchaseOrderFormData {
  supplierId: string;
  orderDate: string;
  expectedDeliveryDate?: string;
  remarks?: string;
  lineItems: PurchaseOrderLineItemInput[];
}

// ─── Search / filter params ──────────────────────────────────────────────────

export interface PurchaseOrderSearchParams {
  supplierId?: string;
  status?: PurchaseOrderStatus;
  fromDate?: string;
  toDate?: string;
}

// ─── Reconciliation (from GET /api/purchase-orders/:id/reconciliation) ─────────

export interface PurchaseOrderReconciliationLine {
  purchaseOrderLineItemId: string;
  productVariantId: string;
  sku: string;
  orderedQuantity: number;
  receivedQuantity: number;
  pendingQuantity: number;
  expectedCostPrice: number;
  averageActualCostPrice?: number;
  costVarianceAmount: number;
  // W3 slice 2: billed / returned derived separately per line.
  billedQuantity: number;
  billingOnHoldQuantity: number;
  notBilledQuantity: number;
  returnedQuantity: number;
  freeReceivedQuantity?: number;   // W3 slice 3
  netReceivedQuantity: number;
}

export interface PurchaseOrderReconciliation {
  purchaseOrderId: string;
  poNumber: string;
  status: PurchaseOrderStatus;
  lines: PurchaseOrderReconciliationLine[];
  totalCostVariance: number;
  isDirectPurchase?: boolean;
}
