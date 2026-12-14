// src/types/supplierBill.ts
// C4 Step 2 — supplier bill posting UI. Mirrors backend
// PostSupplierBill_Command / _Response, IssueSupplierBillDiscrepancyToken_*,
// ApproveSupplierBillDiscrepancy_*.

export interface PostSupplierBillLineInput {
  lineNumber: number;
  productVariantId: string;
  billedQuantity: number;
  billedUnitCost: number;
  lineTaxRate: number;
  lineTaxAmount: number;
  matchedGoodsReceiptLineItemId?: string;
}

export interface PostSupplierBillInput {
  supplierId: string;
  purchaseOrderId?: string;
  billNumber: string;
  billDate: string; // yyyy-MM-dd
  remarks?: string;
  lines: PostSupplierBillLineInput[];
}

export type SupplierBillLineMatchState =
  | 'Unmatched'
  | 'Matched'
  | 'DiscrepancyPendingApproval'
  | 'DiscrepancyApproved';

export interface PostSupplierBillLineResult {
  supplierBillLineItemId: string;
  lineNumber: number;
  matchState: SupplierBillLineMatchState;
  matchedQuantity?: number;
  matchedUnitCost?: number;
  varianceQuantity?: number;
  varianceUnitCost?: number;
}

export type SupplierBillState = 'Draft' | 'Posted' | 'Disputed' | 'Voided';

export interface PostSupplierBillResult {
  supplierBillId: string;
  billNumber: string;
  state: SupplierBillState;
  grandTotal: number;
  lines: PostSupplierBillLineResult[];
}

export interface IssueSupplierBillDiscrepancyTokenResult {
  approvalTokenId: string;
  managerName: string;
  expiresAt: string;
}

export interface ApproveSupplierBillDiscrepancyResult {
  supplierBillId: string;
  billNumber: string;
  state: SupplierBillState;
  linesApproved: number;
  linesRemaining: number;
}

// ─── Line working-model for the form (derived from a GRN line, editable) ────

export interface SupplierBillFormLine {
  lineNumber: number;
  sku: string;
  productVariantId: string;
  goodsReceiptLineItemId: string;
  receivedQuantity: number;
  actualCostPrice: number;
  billedQuantity: string; // kept as string for controlled input
  billedUnitCost: string;
  lineTaxRatePercent: string; // entered as a percentage, e.g. "5" for 5%
}

// ─── Supplier bill list (GET /api/supplier-bills?supplierId=) — G-08 ─────────

export interface SupplierBillListLine {
  supplierBillLineItemId: string;
  lineNumber: number;
  sku: string;
  billedQuantity: number;
  billedUnitCost: number;
  matchedQuantity?: number;
  matchedUnitCost?: number;
  varianceQuantity?: number;
  varianceUnitCost?: number;
  lineTotal: number;
  matchState: SupplierBillLineMatchState;
}

export interface SupplierBillListItem {
  supplierBillId: string;
  billNumber: string;
  billDate: string;
  state: SupplierBillState;
  grandTotal: number;
  createdAt: string;
  postedAt?: string;
  lines: SupplierBillListLine[];
}
