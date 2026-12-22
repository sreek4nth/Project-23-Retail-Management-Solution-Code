// W3 slice 5 (NR-13, NR-24; check W3-03): supplier documents taken in for human review.
import type { StockLocationKind } from './stockPlaces';

export type SupplierDocumentStatus = 'Received' | 'ReviewRequired' | 'Approved' | 'Posted' | 'Rejected';

export interface SupplierDocumentDraftLine {
  supplierItemText?: string | null;
  productVariantId?: string | null;
  productLabel?: string | null;
  quantity: number;
  freeQuantity: number;
  unitCost: number;
  lineDiscountAmount: number;
  taxRate: number;     // % as printed (18 = 18%)
  taxAmount: number;
}

export interface SupplierDocumentDraft {
  supplierId?: string | null;
  billNumber?: string | null;
  billDate?: string | null;   // yyyy-MM-dd
  receivingKind?: StockLocationKind | null;
  receivingLocationId?: string | null;
  billDiscountAmount: number;
  freightAmount: number;
  otherChargesAmount: number;
  roundingAmount: number;
  printedTotal?: number | null;   // W3 slice 8: total printed on the supplier's bill
  remarks?: string | null;
  lines: SupplierDocumentDraftLine[];
  uncertainFields: string[];
}

export interface SupplierDocumentEvent {
  occurredAt: string;
  event: string;
  message?: string | null;
  durationMs?: number | null;
  draftVersion?: number | null;
}

export interface SupplierDocument {
  documentId: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  pageCount?: number | null;
  sha256: string;
  status: SupplierDocumentStatus;
  extractionMethod: string;
  draftVersion: number;
  approvedVersion?: number | null;
  draft: SupplierDocumentDraft;
  postedPurchaseOrderId?: string | null;
  postedSupplierBillId?: string | null;
  rejectedReason?: string | null;
  createdAt: string;
  isDuplicate: boolean;
  extractedText?: string | null;   // W3 slice 6
  templateId?: string | null;
  templateVersion?: number | null;
  templateName?: string | null;
  textSource?: 'PdfText' | 'Ocr' | null;   // W3 slice 7
  unsureWords?: string[];
  providerEnabled?: boolean;   // W3 slice 9
  problems: string[];
  events: SupplierDocumentEvent[];
}

export interface SupplierDocumentListItem {
  documentId: string;
  fileName: string;
  status: SupplierDocumentStatus;
  extractionMethod: string;
  draftVersion: number;
  billNumber?: string | null;
  createdAt: string;
  lineCount?: number;        // W3 slice 8
  notMatchedCount?: number;
  toCheckCount?: number;
}

export interface SupplierDocumentList {
  items: SupplierDocumentListItem[];
  statusCounts?: Record<string, number>;   // W3 slice 8
  totalCount: number;
  page: number;
  pageSize: number;
}

// W3 slice 6: reading templates (versioned) and supplier item aliases.
export interface SupplierTemplateRules {
  matchText?: string | null;
  billNumberPattern?: string | null;
  billDatePattern?: string | null;
  dateFormats: string[];
  linePattern?: string | null;
  billDiscountPattern?: string | null;
  freightPattern?: string | null;
  otherChargesPattern?: string | null;
  roundingPattern?: string | null;
  totalPattern?: string | null;
}

export interface SupplierDocumentTemplate {
  templateId: string;
  familyId: string;
  version: number;
  isCurrent: boolean;
  isActive: boolean;
  supplierId: string;
  supplierName: string;
  name: string;
  rules: SupplierTemplateRules;
  createdAt: string;
}

export interface TemplatePreview {
  draft: SupplierDocumentDraft;
  notes: string[];
  ruleProblems: string[];
  printedTotal?: number | null;
  matchTextFound: boolean;
}

export interface SupplierItemAlias {
  aliasId: string;
  supplierId: string;
  supplierItemText: string;
  productVariantId: string;
  productLabel: string;
  source: 'Manual' | 'Learned' | string;
  createdAt: string;
}

// W3 slice 8: review workspace figures for the saved draft (from the server).
export interface ReviewLine {
  index: number;
  supplierItemText?: string | null;
  productVariantId?: string | null;
  productLabel?: string | null;
  match: 'Matched' | 'NotMatched' | 'ToCheck';
  paidQuantity: number;
  freeQuantity: number;
  unitCost: number;
  lineDiscountAmount: number;
  taxAmount: number;
  lineTotal: number;
  stockNow?: number | null;
  stockAfterPosting?: number | null;
  suggestions: { productVariantId: string; label: string }[];
  allocatedBillDiscount?: number | null;
  allocatedCharges?: number | null;
  includedTax?: number | null;
  allocatedRemainder?: number | null;
  landedValue?: number | null;
  landedUnitCost?: number | null;
}

export interface SupplierDocumentReview {
  documentId: string;
  draftVersion: number;
  status: SupplierDocumentStatus;
  lines: ReviewLine[];
  matchedLines: number;
  notMatchedLines: number;
  valuesToCheck: number;
  linesTotal: number;
  billDiscountAmount: number;
  charges: number;
  roundingAmount: number;
  serverTotal: number;
  printedTotal?: number | null;
  difference?: number | null;
  costingPolicy: string;
  costingStatus: string;
  allocationRemainder?: number | null;
  costingIsPreview: boolean;
  problems: string[];
}
