// ─── Customer (Phase 4) ───────────────────────────────────────────────────────

export interface Customer {
  id: string;
  name: string;
  mobileNumber: string;
  email?: string;
  address?: string;
  isActive: boolean;
  totalPurchases: number;
  totalSpend: number;
  createdAt: string;
  updatedAt?: string;
}

export interface CustomerFormData {
  name: string;
  mobileNumber: string;
  email?: string;
  address?: string;
}

// ─── Purchase History ─────────────────────────────────────────────────────────

export interface CustomerPurchaseHistoryItem {
  saleId: string;
  invoiceNumber: string;
  invoiceDate: string;
  grandTotal: number;
  itemCount: number;
  paymentSummary: string;
}

// ─── Spending Summary ─────────────────────────────────────────────────────────

export interface CustomerSpendingSummary {
  customerId: string;
  customerName: string;
  invoiceCount: number;
  totalSpend: number;
  averageInvoiceValue: number;
  lastPurchaseDate?: string;
}

// ─── Customer search result (lightweight, for POS picker) ────────────────────

export interface CustomerSearchResult {
  id: string;
  name: string;
  mobileNumber: string;
  email?: string;
}
// ─── Collections (C4 Step 2 — customer debt collection UI) ──────────────────
// Posts against /api/collections. Mirrors backend RecordCollection_Command /
// GetCollections_Query / IssueCollectionReversalToken / ReverseCollection.

export type CollectionPaymentMode = 'Cash' | 'UPI' | 'Card';

export interface RecordCollectionInput {
  customerId: string;
  amount: number;
  paymentMode: CollectionPaymentMode;
  referenceNumber?: string;
  notes?: string;
  // Duplicate-request protection (C4 runbook Step 5 item 4): generate once per
  // user attempt and reuse on retry of the SAME attempt (e.g. after a lost
  // HTTP response), never on a genuinely new collection.
  idempotencyKey?: string;
  shopId?: string; // W4 slice 1: books of this shop when there is no open shift
}

export interface RecordCollectionResult {
  collectionId: string;
  customerId: string;
  amount: number;
  appliedAmount: number;
  unappliedAmount: number;
  allocationsCreated: number;
  collectedAt: string;
  currentExposure: number;
}

export interface CustomerCollectionHistoryItem {
  collectionId: string;
  amount: number;
  appliedAmount: number;
  unappliedAmount: number;
  paymentMode: string;
  referenceNumber?: string;
  collectedAt: string;
  reversedAt?: string;
}

export interface IssueCollectionReversalTokenResult {
  approvalTokenId: string;
  managerName: string;
  expiresAt: string;
}

export interface ReverseCollectionResult {
  collectionId: string;
  customerId: string;
  reversedAmount: number;
  reversedAt: string;
  currentExposure: number;
}
