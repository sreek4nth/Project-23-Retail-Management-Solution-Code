// src/types/gst.ts
// Phase 7 — GST Configuration, HSN Management, GST Invoice, Printing & Audit types.
// Phase 9 — extended AuditActionLabel with Purchase Order / Goods Receipt actions.
// All types match the C# backend response/command DTOs exactly.

// ─── 7.1 GST Configuration ────────────────────────────────────────────────────

export type GstType = 'Intrastate' | 'Interstate';

export interface GstConfiguration {
  id: string;
  tenantId: string;
  gstRegistrationNumber: string;
  legalBusinessName: string;
  isInterStateEnabled: boolean;
  defaultGstType: GstType;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface SetupGstConfigRequest {
  gstRegistrationNumber: string;
  legalBusinessName: string;
  isInterStateEnabled: boolean;
  defaultGstType: GstType;
}

// ─── 7.2 HSN Management ───────────────────────────────────────────────────────

export interface HsnCode {
  id: string;
  tenantId: string;
  hsnCode: string;
  description: string;
  gstRatePercent: number;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface HsnCodeFormData {
  hsnCode: string;
  description: string;
  gstRatePercent: number;
}

export interface ProductTaxMapping {
  id: string;
  tenantId: string;
  productVariantId: string;
  hsnCodeId: string;
  hsnCode: string;
  gstRatePercent: number;
  effectiveFrom: string;
}

export interface SetProductTaxMappingRequest {
  productVariantId: string;
  hsnCodeId: string;
}

// ─── 7.3 GST Invoice ─────────────────────────────────────────────────────────

export interface GstInvoiceLineItem {
  productName: string;
  sku: string;
  hsnCode: string;
  quantity: number;
  // W2 slice 4a: unit the line was sold in, as saved on the line (null = base unit).
  enteredUnitCode?: string | null;
  enteredUnitFactor?: number | null;
  enteredQuantity?: number | null;
  unitPrice: number;
  lineDiscountAmount: number;
  taxableAmount: number;
  gstRatePercent: number;
  totalGstAmount: number;
  cgstRate: number;
  cgstAmount: number;
  sgstRate: number;
  sgstAmount: number;
  igstRate: number;
  igstAmount: number;
  lineTotal: number;
}

export interface GstInvoiceSummary {
  saleId: string;
  invoiceNumber: string;
  invoiceDate: string;
  // W2 slice 1 (GAP-W0-006): posting time (UTC ISO). invoiceDate is a date only.
  postedAt?: string;
  gstType: GstType | null;
  supplierGstin: string;
  legalBusinessName: string;
  customerName?: string;
  items: GstInvoiceLineItem[];
  subTotal: number;
  itemDiscountTotal: number;
  invoiceDiscountAmount: number;
  taxableTotal: number;
  totalCgst: number;
  totalSgst: number;
  totalIgst: number;
  totalGst: number;
  grandTotal: number;
  payments: { paymentMode: string; amount: number }[];
  // C4 P0-5: set when the sale was voided (invoice cancelled; number never reused).
  cancelledAt?: string | null;
}

// ─── 7.4 Printing ─────────────────────────────────────────────────────────────

export type PrintType = 'Original' | 'Reprint';
export type ReceiptFormat = 'Thermal' | 'A4';

// W5 slice 3 (W5-03): the print profile of the counter / shop (defaults: thermal, 80 mm, no reason needed).
export interface PrintProfile {
  defaultFormat: 'thermal' | 'a4';
  receiptWidth: '80mm' | '58mm' | 'text-40' | 'text-80';   // W5.1-2a: text-40 / text-80 = dot-matrix text
  footerText: string;
  reprintReasonRequired: boolean;
  shopId: string | null;
  counterId: string | null;
}

export interface PrintInvoiceResponse {
  printLogId: string;
  printType: PrintType;
  copyNumber?: number;
  receiptFormat?: ReceiptFormat;
  profile?: PrintProfile;
  invoice: GstInvoiceSummary;
}

export interface TestPrintResponse {
  profile: PrintProfile;
  format: ReceiptFormat;
  printedAt: string;
  shopLabel: string;
  printedBy: string;
}

export interface ShareInvoiceResponse {
  text: string;
  phone: string;
  invoiceNumber: string;
}

export interface PrintHistoryEntry {
  id: string;
  invoiceId: string;
  printedByUserName: string;
  printedAt: string;
  printType: PrintType;
  receiptFormat: ReceiptFormat;
  copyNumber?: number | null;
  reason?: string | null;
}

// ─── 7.5 Audit Log ───────────────────────────────────────────────────────────

export type AuditActionLabel =
  | 'GstConfigurationCreated'
  | 'GstConfigurationUpdated'
  | 'HsnCodeCreated'
  | 'HsnCodeUpdated'
  | 'ProductTaxMappingSet'
  | 'InvoiceGenerated'
  | 'InvoicePrinted'
  | 'InvoiceReprinted'
  | 'StockEntryAdded'
  | 'StockAdjusted'
  | 'SaleReturn'
  | 'ExchangeProcessed'
  | 'RefundRecorded'
  | 'UserLoggedIn'
  | 'UserRegistered'
  // Phase 9 — Purchase Orders
  | 'PurchaseOrderCreated'
  | 'PurchaseOrderUpdated'
  | 'PurchaseOrderSubmitted'
  | 'PurchaseOrderApproved'
  | 'PurchaseOrderCancelled'
  | 'PurchaseOrderClosed'
  | 'GoodsReceiptPosted'
  // W1 slice 8a: login events
  | 'LoginFailed'
  | 'LoginRefusedLocked'
  | 'AccountLocked'
  // W1 slice 8b: support access
  | 'SupportAccountChanged'
  | 'SupportAccessGranted'
  | 'SupportAccessRevoked'
  | 'SupportAccessRefused';

export interface AuditLogEntry {
  id: string;
  userId: string;
  userRole: string;
  action: AuditActionLabel;
  entityType: string;
  entityId?: string;
  description: string;
  occurredAt: string;
  ipAddress?: string;
}

export interface AuditLogResponse {
  items: AuditLogEntry[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface AuditLogQueryParams {
  page?: number;
  pageSize?: number;
  fromDate?: string;
  toDate?: string;
  action?: AuditActionLabel;
}