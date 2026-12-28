// ─── Product Search (Module 3.1) ──────────────────────────────────────────────
export interface SellableProductSearchResult {
  productVariantId: string;
  productId: string;
  productName: string;
  productCode: string;
  sku: string;
  size?: string;
  color?: string;
  categoryName: string;
  sellingPrice: number;
  gstRate: number;
  quantityAvailable: number;
  isTaxInclusive: boolean;
  // W7-4 (GAP-W7-003): the code was a barcode that sells in one of the item's units (for example BOX = 12 PCS);
  // one scan adds 1 of that unit. Absent = 1 base unit.
  scannedUnitId?: string | null;
  scannedUnitCode?: string | null;
  scannedUnitFactor?: number | null;
}

// ─── Billing Cart (3.2) + Discount Engine (3.3) + GST (3.4) ───────────────────
export type DiscountType = 'Percentage' | 'Fixed';

// Client-side only — not persisted to the backend until checkout (Module 3.7).
export interface CartItem {
  productVariantId: string;
  productName: string;
  sku: string;
  size?: string;
  color?: string;
  sellingPrice: number;
  gstRate: number;
  quantityAvailable: number;
  quantity: number;
  lineDiscountType?: DiscountType;
  lineDiscountValue?: number;
  isTaxInclusive: boolean;
  // C4 P0-5: manager-approved manual selling price; undefined = catalogue price.
  overrideUnitPrice?: number;
  // W1 slice 7c (NR-06): selling rates. productId is needed to load the item's rates;
  // rates = the item's rates that have a price; rateSlot/rateUnitPrice/rateName = the rate chosen
  // (undefined = selling price). The server takes the price from the rate itself.
  productId?: string;
  rates?: { slot: number; price: number }[];
  rateSlot?: number;
  rateUnitPrice?: number;
  rateName?: string;
  // W2 slice 4a (GAP-W1-026): the line is typed in one of the item's units (for example TIN).
  // quantity stays the base quantity (enteredQuantity x unitFactor); prices stay per base unit.
  unitId?: string;
  unitCode?: string;
  unitFactor?: number;
  enteredQuantity?: number;
  // W2 slice 6b (NR-09): the line comes from an estimate. Quantity, unit and price are the
  // estimate's and cannot be changed here; the server checks them again.
  estimateLineId?: string;
  estimateNumber?: string;
}

export interface InvoiceDiscount {
  type?: DiscountType;
  value?: number;
}

// ─── Payment Processing (Module 3.5) ───────────────────────────────────────────
export type PaymentMode = 'Cash' | 'UPI' | 'Card';

export interface PaymentSplitEntry {
  id: string; // client-side only, for React keys
  paymentMode: PaymentMode;
  amount: number;
  referenceNumber?: string;
  // C3 DEC-04: tender accounting
  cashReceived?: number;
  cashApplied?: number;
  changeGiven?: number;
  operator?: string;
}

// ─── Invoice display shape (used by InvoiceView) ───────────────────────────────
export interface InvoicePreview {
  saleId: string;
  invoiceNumber: string;
  invoiceDate: string;
  customerName?: string;  // Phase 4 — optional linked customer name
  items: {
    productName: string;
    sku: string;
    quantity: number;
    unitPrice: number;
    lineDiscountAmount: number;
    taxableAmount: number;
    gstRate: number;
    gstAmount: number;
    lineTotal: number;
  }[];
  subTotal: number;
  itemDiscountTotal: number;
  invoiceDiscountAmount: number;
  taxableTotal: number;
  gstTotal: number;
  grandTotal: number;
  payments: PaymentSplitEntry[];
  // C4 final run, G-02: amount left on the customer's account for a credit sale.
  creditAmount?: number;
}

// ─── Complete Sale (Module 3.7) — the real backend request/response ───────────
export interface CompleteSaleLineRequest {
  productVariantId: string;
  quantity: number;
  lineDiscountType?: DiscountType;
  lineDiscountValue?: number;
  // C4 P0-5: manual selling price (needs manager approval).
  overrideUnitPrice?: number;
  // W1 slice 7c: selling rate slot 1-5 (undefined = selling price).
  rateSlot?: number;
  // W2 slice 4a: unit the quantity was typed in; quantity must then be the base quantity.
  unitId?: string;
  enteredQuantity?: number;
  // W2 slice 6b: estimate line this bill line converts (each converts once).
  estimateLineId?: string;
}

export interface CompleteSalePaymentRequest {
  paymentMode: PaymentMode;
  amount: number;
  referenceNumber?: string;
  // C3 DEC-04: tender accounting. Cash: cashReceived required. Non-cash: operator required.
  cashReceived?: number;
  cashApplied?: number;
  changeGiven?: number;
  operator?: string;
}

export interface CompleteSaleRequest {
  // Phase 4 — optional customer link. Undefined = walk-in.
  customerId?: string;
  customerReference?: string;
  items: CompleteSaleLineRequest[];
  invoiceDiscountType?: DiscountType;
  invoiceDiscountValue?: number;
  payments: CompleteSalePaymentRequest[];
  // C3: the total the cashier's screen displayed. The server rejects the sale
  // with code reprice_acknowledgement_required if its computed total differs.
  acknowledgedGrandTotal?: number;
  // C3 DEC-06: required when a >10% discount triggers manager approval.
  managerApprovalTokenId?: string;
  // C4 final run, G-02: owner/manager credit sale (no tender for the credit portion).
  isCreditSale?: boolean;
  // W4 slice 7: a second owner/manager's approval for a credit sale above the customer's limit.
  creditApprovalTokenId?: string;
}

export interface CompleteSaleItemResponse {
  productName: string;
  sku: string;
  quantity: number;
  unitPrice: number;
  lineDiscountAmount: number;
  taxableAmount: number;
  gstRate: number;
  gstAmount: number;
  lineTotal: number;
  // W2 slice 4a: unit the line was sold in (null = base unit).
  enteredUnitCode?: string | null;
  enteredQuantity?: number | null;
}

export interface CompleteSaleResponse {
  saleId: string;
  invoiceNumber: string;
  invoiceDate: string;
  customerId?: string;      // Phase 4
  customerName?: string;    // Phase 4
  items: CompleteSaleItemResponse[];
  subTotal: number;
  itemDiscountTotal: number;
  invoiceDiscountAmount: number;
  taxableTotal: number;
  gstTotal: number;
  grandTotal: number;
}
