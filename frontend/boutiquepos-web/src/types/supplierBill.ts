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
  // W3 slice 3: as printed on the bill
  freeQuantity?: number;
  lineDiscountAmount?: number;
}

export interface PostSupplierBillInput {
  supplierId: string;
  purchaseOrderId?: string;
  billNumber: string;
  billDate: string; // yyyy-MM-dd
  remarks?: string;
  // W3 slice 3: bill-level cost parts as printed on the bill
  billDiscountAmount?: number;
  freightAmount?: number;
  otherChargesAmount?: number;
  roundingAmount?: number;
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
  costingStatus?: string | null;   // W3 slice 3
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
  // W3 slice 3
  receivedFreeQuantity: number;
  freeQuantity: string;
  lineDiscount: string;
}

// W3 slice 3: costing worksheet of a bill (GET /api/supplier-bills/:id/costing).
export interface SupplierBillCostingLine {
  lineNumber: number;
  productVariantId: string;
  sku: string;
  productName: string;
  billedQuantity: number;
  freeQuantity: number;
  billedUnitCost: number;
  lineSubTotal: number;
  lineDiscountAmount: number;
  lineTaxRatePercent: number;
  lineTaxAmount: number;
  lineTotal: number;
  allocatedBillDiscount?: number | null;
  allocatedCharges?: number | null;
  includedTax?: number | null;
  allocatedRemainder?: number | null;
  landedValue?: number | null;
  landedUnitCost?: number | null;
}

export interface SupplierBillCosting {
  supplierBillId: string;
  billNumber: string;
  supplierName: string;
  billDate: string;
  state: string;
  subTotal: number;
  taxTotal: number;
  billDiscountAmount: number;
  freightAmount: number;
  otherChargesAmount: number;
  roundingAmount: number;
  grandTotal: number;
  costingPolicy?: string | null;
  costingStatus?: string | null;
  allocationRemainder?: number | null;
  isAllocated: boolean;
  reconciledTotal?: number | null;
  difference?: number | null;
  lines: SupplierBillCostingLine[];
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

// W3 slice 4 (NR-17; check W3-02): supplier terms, later cash discount and the bill settlement view.
export interface SupplierTerms {
  supplierId: string;
  creditDays?: number | null;
  cashDiscountPercent?: number | null;
  cashDiscountDays?: number | null;
}

export interface SupplierCashDiscountResult {
  cashDiscountId: string;
  supplierBillId: string;
  billNumber: string;
  discountDate: string;
  amount: number;
  withinTerms: boolean;
  status: 'Posted' | 'Reversed';
  isReplay?: boolean;
}

export interface SupplierBillSettlement {
  supplierBillId: string;
  billNumber: string;
  billDate: string;
  state: string;
  grandTotal: number;
  dueDate?: string | null;
  termsCashDiscountPercent?: number | null;
  cashDiscountUntil?: string | null;
  cashDiscounts: {
    cashDiscountId: string;
    discountDate: string;
    amount: number;
    withinTerms: boolean;
    reference?: string | null;
    status: 'Posted' | 'Reversed';
    reversalReason?: string | null;
  }[];
  ledger: { occurredAt: string; movementType: string; amountDelta: number; reason: string }[];
  netOwed: number;
}
