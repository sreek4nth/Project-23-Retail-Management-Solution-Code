// W3 slice 2 (NR-11): direct purchase - stock and supplier bill in one posting.
export interface DirectPurchaseLineInput {
  productVariantId: string;
  quantity: number;   // base unit, paid
  freeQuantity: number;        // W3 slice 3: free units (needs the free-goods costing rule)
  lineDiscountAmount: number;  // W3 slice 3: as printed on the bill
  unitCost: number;   // per base unit, before tax, as billed
  taxRate: number;    // % as printed on the bill
  taxAmount: number;  // as printed on the bill
}

export interface DirectPurchaseRequest {
  supplierId: string;
  billNumber: string;
  billDate: string; // yyyy-MM-dd
  receivingKind?: 'Shop' | 'Godown';
  receivingLocationId?: string;
  remarks?: string;
  // W3 slice 3: bill-level cost parts as printed on the bill
  billDiscountAmount: number;
  freightAmount: number;
  otherChargesAmount: number;
  roundingAmount: number;
  lines: DirectPurchaseLineInput[];
}

export interface DirectPurchaseResult {
  purchaseOrderId: string;
  purchaseNumber: string;
  goodsReceiptId: string;
  receiptNumber: string;
  supplierBillId: string;
  billNumber: string;
  billState: string;
  grandTotal: number;
  receivingLabel?: string | null;
  costingStatus?: string | null;
  isReplay?: boolean;
}
