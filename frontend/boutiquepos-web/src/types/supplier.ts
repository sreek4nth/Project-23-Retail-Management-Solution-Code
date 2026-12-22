// ─── Enums ────────────────────────────────────────────────────────────────────

export type SupplierType =
  | 'General'
  | 'Manufacturer'
  | 'Distributor'
  | 'Importer'
  | 'LocalVendor';

export type PaymentTerms =
  | 'Immediate'
  | 'Net7'
  | 'Net15'
  | 'Net30'
  | 'Net60';

// ─── Supplier list item (from GET /api/suppliers) ─────────────────────────────

export interface SupplierListItem {
  supplierId: string;
  supplierCode: string;
  name: string;
  isActive: boolean;
  isPreferred: boolean;
  supplierType: SupplierType;
  contactPersonName?: string;
  phone?: string;
  city?: string;
  gstin?: string;
  remarks?: string;
  createdAt: string;
}

// ─── Supplier detail (from GET /api/suppliers/:id) ───────────────────────────

export interface SupplierDetail {
  supplierId: string;
  supplierCode: string;
  name: string;
  isActive: boolean;
  isPreferred: boolean;
  supplierType: SupplierType;
  remarks?: string;
  createdAt: string;
  updatedAt?: string;
  // Contact
  contactPersonName?: string;
  phone?: string;
  email?: string;
  gstin?: string;
  addressLine1?: string;
  city?: string;
  state?: string;
  pincode?: string;
  paymentTerms?: PaymentTerms;
}

// ─── Form data (create & update share the same shape) ────────────────────────

export interface SupplierFormData {
  // Master
  name: string;
  isPreferred: boolean;
  supplierType: SupplierType;
  remarks?: string;
  // Contact
  contactPersonName?: string;
  phone?: string;
  email?: string;
  gstin?: string;
  addressLine1?: string;
  city?: string;
  state?: string;
  pincode?: string;
  paymentTerms?: PaymentTerms;
}

// ─── Purchase history item ────────────────────────────────────────────────────

export interface SupplierPurchaseHistoryItem {
  stockEntryId: string;
  productName: string;
  sku: string;
  variantLabel?: string;
  quantity: number;
  // W2 slice 3: null when the user may not see cost.
  costPrice: number | null;
  totalValue: number | null;
  referenceNumber?: string;
  entryDate: string;
  notes?: string;
}

// ─── Search params ────────────────────────────────────────────────────────────

export interface SupplierSearchParams {
  name?: string;
  phone?: string;
  gstin?: string;
  city?: string;
  contactPerson?: string;
  isActive?: boolean;
}
// ─── Supplier Payments (C4 Step 2 — supplier payment posting UI) ─────────────
// Posts against /api/supplier-payments. Mirrors backend
// RecordSupplierPayment_Command / _Response.

export type SupplierPaymentMode = 'Cash' | 'UPI' | 'Card';

export interface RecordSupplierPaymentInput {
  supplierId: string;
  paymentDate: string; // yyyy-MM-dd
  amount: number;
  paymentMode: SupplierPaymentMode;
  reference?: string;
  remarks?: string;
  shopId?: string; // W4 slice 1: books of this shop when there is no open shift
  // W4 slice 3: bills chosen on the screen (the rest oldest first). Never more than is owed (G-19).
  allocations?: { supplierBillId: string; amount: number }[];
}

// W4 slice 3: GET /api/supplier-payments/supplier/{id}/open-bills
export interface SupplierOpenBill {
  supplierBillId: string;
  billNumber: string;
  postedAt: string;
  amount: number;
  open: number;
  ageDays: number;
}
export interface SupplierOpenBills {
  shopId: string | null;
  legalEntityId: string | null;
  totalOpen: number;
  bills: SupplierOpenBill[];
}

// W4 slice 3: GET /api/supplier-payments/supplier/{id}
export interface SupplierPaymentItem {
  supplierPaymentId: string;
  paymentDate: string;
  amount: number;
  paymentMode: string;
  reference: string | null;
  legalEntityId: string | null;
  reversedAt: string | null;
  reversalReason: string | null;
  bills: { billNumber: string; amount: number; reversed: boolean }[];
}

export interface RecordSupplierPaymentResult {
  supplierPaymentId: string;
  amount: number;
  supplierBalanceAfter: number;
}
