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
}

export interface SupplierDocumentList {
  items: SupplierDocumentListItem[];
  totalCount: number;
  page: number;
  pageSize: number;
}
