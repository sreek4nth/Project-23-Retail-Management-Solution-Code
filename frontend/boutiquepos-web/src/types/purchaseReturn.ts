// src/types/purchaseReturn.ts
// C4 final run, G-04 — minimal purchase-return workflow (maintainer decision 09 Dec 2026).

export interface PurchaseReturnEligibleLine {
  goodsReceiptLineItemId: string;
  productVariantId: string;
  sku: string;
  receivedQuantity: number;
  returnedQuantity: number;
  eligibleQuantity: number;
  unitCost: number;
  quantityOnHand: number;
}

export interface PurchaseReturnSummaryLine {
  productVariantId: string;
  sku: string;
  returnedQuantity: number;
  unitCost: number;
  costValue: number;
}

export interface PurchaseReturnSummary {
  purchaseReturnId: string;
  returnNumber: string;
  returnDate: string;
  reason: string;
  state: string;
  totalQuantity: number;
  totalCostValue: number;
  postedAt?: string | null;
  lines: PurchaseReturnSummaryLine[];
}

export interface PurchaseReturnsForReceipt {
  goodsReceiptId: string;
  receiptNumber: string;
  supplierId: string;
  lines: PurchaseReturnEligibleLine[];
  returns: PurchaseReturnSummary[];
}

export interface PostPurchaseReturnInput {
  supplierId: string;
  goodsReceiptId: string;
  returnDate: string;
  reason: string;
  managerEmail: string;
  pin: string;
  lines: {
    lineNumber: number;
    productVariantId: string;
    goodsReceiptLineItemId: string;
    returnedQuantity: number;
  }[];
}

export interface PostPurchaseReturnResult {
  purchaseReturnId: string;
  returnNumber: string;
  state: string;
  totalQuantity: number;
  totalCostValue: number;
  isReplay: boolean;
}
