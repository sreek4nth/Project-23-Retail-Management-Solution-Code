// ─────────────────────────────────────────────────────────────────────────────
// BoutiquePOS Phase 5 — Returns, Exchanges & Refunds
// src/types/returns.ts
// ─────────────────────────────────────────────────────────────────────────────

export type ReturnStatus = 'Pending' | 'Approved' | 'Refunded' | 'Completed';
export type RefundReservationState = 'Pending' | 'Unknown' | 'Settled' | 'Failed' | 'Cancelled';
/** C4 P1-E: whether a RefundTransaction is confirmed money-out, independent of reservation state. */
export type RefundConfirmationStatus = 'Confirmed' | 'PendingConfirmation' | 'FailedConfirmation';
export type RefundMode   = 'Cash' | 'UPI' | 'StoreCredit';
export type MovementType = 'StockEntry' | 'Adjustment' | 'Sale' | 'SaleReturn' | 'Exchange';

// ── Returnable items (GET /returns/invoice/{saleId}/items) ────────────────────

export interface ReturnableItem {
  saleItemId: string;
  productVariantId: string;
  productName: string;
  sku: string;
  size?: string;
  color?: string;
  soldQuantity: number;
  alreadyReturnedQuantity: number;
  returnableQuantity: number;
  unitPrice: number;
  maxRefundableAmount: number;
  // W2 slice 4b: the unit the line was sold in (null = base unit). Quantities stay in the base unit.
  saleUnitCode?: string | null;
  saleUnitFactor?: number | null;
}

export interface ReturnableItemsResponse {
  saleId: string;
  invoiceNumber: string;
  saleDate: string;
  customerName?: string;
  originalTotal: number;
  items: ReturnableItem[];
  maxTotalRefundable: number;
}

// ── Process Return (POST /returns) ────────────────────────────────────────────

export interface ReturnItemInput {
  saleItemId: string;
  returnQuantity: number;
  // C4 final run (D.4, ADR-003): where the returned goods go. Omitted = Resellable.
  disposition?: 'Resellable' | 'Damaged' | 'Quarantined';
}

export interface ProcessReturnRequest {
  originalSaleId: string;
  items: ReturnItemInput[];
  returnReason: string;
  notes?: string;
  /** C4: manager token when a cashier's refund exceeds the return limit. */
  returnApprovalTokenId?: string;
  /** W4 slice 7: the cross-shop delivery this return belongs to, and where the goods go back. */
  deliveryTaskId?: string;
  returnLocationKind?: 'Shop' | 'Godown';
  returnLocationId?: string;
}

export interface ProcessReturnItemResponse {
  saleReturnItemId: string;
  productVariantId: string;
  productName: string;
  sku: string;
  returnQuantity: number;
  unitPrice: number;
  lineTotal: number;
}

export interface ProcessReturnResponse {
  saleReturnId: string;
  originalSaleId: string;
  invoiceNumber: string;
  returnDate: string;
  status: ReturnStatus;
  totalRefundableAmount: number;
  returnReason: string;
  items: ProcessReturnItemResponse[];
}

// ── Process Exchange (POST /returns/exchange) ─────────────────────────────────

// ADR 007: when the replacement costs more (G > R), the cashier tenders the
// difference via normal payment splits (Cash/UPI/Card), same shape as checkout.
export interface ExchangePaymentInput {
  paymentMode: 'Cash' | 'UPI' | 'Card';
  amount: number;
  referenceNumber?: string;
  cashReceived?: number;
  cashApplied?: number;
  changeGiven?: number;
  operator?: string;
}

export interface ProcessExchangeRequest {
  originalSaleId: string;
  returnItems: ReturnItemInput[];
  replacementProductVariantId: string;
  replacementQuantity: number;
  returnReason: string;
  notes?: string;
  // ADR 007 §5.1: a cashier-limit approval token for the return leg (R), when required.
  returnApprovalTokenId?: string;
  // ADR 007 §5.3: extra tenders when the replacement (G) costs more than the return (R).
  payments?: ExchangePaymentInput[];
  // ADR 007 §5.2: how to pay out the leftover when the return (R) is worth more than the
  // replacement (G) and some credit remains unapplied. Omitted when R <= G.
  leftoverRefundMode?: RefundMode;
  leftoverReferenceNumber?: string;
}

export interface ProcessExchangeResponse {
  saleReturnId: string;
  exchangeTransactionId: string;
  originalSaleId: string;
  invoiceNumber: string;
  returnDate: string;
  status: ReturnStatus;
  // ADR 007: R, the server-computed value of the return leg.
  returnValue: number;
  replacementSaleId: string;
  replacementInvoiceNumber: string;
  // ADR 007: G, the replacement sale's grand total (tax included).
  replacementSaleGrandTotal: number;
  replacementGstAmount: number;
  // How much of R was applied as exchange credit toward G: min(R, G).
  exchangeCreditApplied: number;
  // What the customer actually paid in extra tenders (0 when R >= G).
  amountCustomerPaid: number;
  // What the customer was refunded for the leftover (0 when G >= R).
  amountRefundedToCustomer: number;
  leftoverRefundMode?: RefundMode;
  replacementSku: string;
  replacementProductName: string;
  replacementQuantity: number;
  replacementUnitPrice: number;
  returnedItems: ProcessReturnItemResponse[];
}

// ── Record Refund (POST /returns/{id}/refund) ─────────────────────────────────

export interface RecordRefundRequest {
  refundMode: RefundMode;
  refundAmount: number;
  referenceNumber?: string;
}

export interface RecordRefundResponse {
  refundTransactionId: string;
  saleReturnId: string;
  refundMode: RefundMode;
  refundAmount: number;
  referenceNumber?: string;
  refundedAt: string;
  updatedStatus: ReturnStatus;
}

// ── Return detail (GET /returns/{id}) ────────────────────────────────────────

export interface ReturnItemDetail {
  saleReturnItemId: string;
  productVariantId: string;
  productName: string;
  sku: string;
  size?: string;
  color?: string;
  returnQuantity: number;
  unitPrice: number;
  lineTotal: number;
  taxableAmount?: number;
  gstAmount?: number;
}

export interface ExchangeDetail {
  exchangeTransactionId: string;
  replacementProductVariantId: string;
  replacementSku: string;
  replacementProductName: string;
  replacementQuantity: number;
  replacementUnitPrice: number;
  differenceAmount: number;
  // C4 ADR 007 Step 4
  isLegacyExchange: boolean;
  replacementSaleId?: string;
  replacementInvoiceNumber?: string;
  exchangeCreditApplied?: number;
}

export interface RefundDetail {
  refundTransactionId: string;
  refundMode: RefundMode;
  refundAmount: number;
  referenceNumber?: string;
  refundedAt: string;
  refundReservationId?: string;
  /** C4 P1-E: Cash/StoreCredit are always Confirmed. UPI starts PendingConfirmation until a manager verifies it. */
  confirmationStatus: RefundConfirmationStatus;
  confirmedAt?: string | null;
  confirmedByUserId?: string | null;
  confirmationNote?: string | null;
}

/** C4: one per returned line; each is settled (or resolved) exactly once. */
export interface ReservationDetail {
  refundReservationId: string;
  saleReturnItemId: string;
  reservedQuantity: number;
  reservedAmount: number;
  state: RefundReservationState;
  reservedAt: string;
  resolvedAt?: string;
  resolutionReason?: string;
  resolvedByUserId?: string | null;
}

export interface ReturnLedgerEntry {
  returnLedgerId: string;
  productVariantId: string;
  sku: string;
  quantity: number;
  unitPrice: number;
  lineRefundAmount: number;
  movementType: MovementType;
  inventoryLedgerId: string;
  occurredAt: string;
}

export interface ReturnDetail {
  saleReturnId: string;
  originalSaleId: string;
  invoiceNumber: string;
  returnDate: string;
  status: ReturnStatus;
  returnReason: string;
  notes?: string;
  totalRefundableAmount: number;
  duesLowered?: number;      // W5.1-4: goods value that lowered the dues still owed (not money back)
  moneyRefundable?: number;  // W5.1-4: the most that can be paid back for this return
  isExchange: boolean;
  items: ReturnItemDetail[];
  exchange?: ExchangeDetail;
  /** Legacy single-refund view (most recent). Prefer refunds/reservations. */
  refund?: RefundDetail;
  refunds: RefundDetail[];
  reservations: ReservationDetail[];
  /** C4 A03 (2026-12-04): sum of Confirmed refunds actually paid back to the customer - excludes exchange credit. */
  refundedAmount: number;
  /** C4 A03 (2026-12-04): sum of Confirmed refunds applied as exchange credit toward a replacement sale. Never paid back to the customer. */
  exchangeCreditAppliedAmount: number;
  /** C4 P1-E: sum of UPI refunds recorded but not yet confirmed or failed. */
  pendingConfirmationAmount: number;
  /** Reserved and not yet settled (Pending + Unknown), plus pendingConfirmationAmount. */
  outstandingRefundAmount: number;
  ledgerEntries: ReturnLedgerEntry[];
}

// ── C4: return quote (POST /returns/quote) ────────────────────────────────────
export interface ReturnQuoteLine {
  saleItemId: string;
  sku: string;
  productName: string;
  soldQuantity: number;
  previouslyReturnedQuantity: number;
  returnQuantity: number;
  taxableAmount: number;
  gstAmount: number;
  refundAmount: number;
}

export interface ReturnQuote {
  originalSaleId: string;
  lines: ReturnQuoteLine[];
  totalTaxable: number;
  totalGst: number;
  totalRefundable: number;
  /** W5.1-0c (F-47): the part that lowers what the customer still owes on this bill. */
  duesLowered?: number;
  /** W5.1-0c (F-47): the money that can be paid back or used as exchange credit. */
  moneyRefundable?: number;
  cashierReturnApprovalLimit: number;
  approvalRequired: boolean;
}

// ── C4: manager approval for a return above the cashier limit ─────────────────
export interface ReturnApprovalTokenRequest {
  managerEmail: string;
  pin: string;
  originalSaleId: string;
  items: ReturnItemInput[];
}

export interface ReturnApprovalTokenResponse {
  approvalTokenId: string;
  managerName: string;
  expiresAt: string;
  approvedRefundTotal: number;
}

// ── C4: settle every pending line of a return (POST /returns/{id}/settle) ─────
export interface SettleReturnRequest {
  refundMode: RefundMode;
  referenceNumber?: string;
}


export type ResolveUnknownRefundTargetState = 'Settled' | 'Failed';

export interface ResolveUnknownRefundRequest {
  refundReservationId: string;
  targetState: ResolveUnknownRefundTargetState;
  resolutionReason: string;
  refundMode?: RefundMode;
  refundAmount?: number;
  referenceNumber?: string;
}

export interface ResolveUnknownRefundResponse {
  refundReservationId: string;
  resolvedState: RefundReservationState;
  resolvedAt: string;
  refundTransactionId?: string | null;
  saleReturnId: string;
  updatedSaleReturnStatus: ReturnStatus;
}

// ── C4 P1-E: manager confirms/fails a PendingConfirmation UPI refund ──────────
export type ConfirmUpiRefundTargetStatus = 'Confirmed' | 'FailedConfirmation';

export interface ConfirmUpiRefundRequest {
  refundTransactionId: string;
  targetStatus: ConfirmUpiRefundTargetStatus;
  note: string;
}

export interface ConfirmUpiRefundResponse {
  refundTransactionId: string;
  confirmationStatus: RefundConfirmationStatus;
  confirmedAt: string;
  confirmedByUserId: string;
}
export interface SettleReturnResponse {
  saleReturnId: string;
  settledCount: number;
  settledAmount: number;
  unknownRemaining: number;
  updatedStatus: ReturnStatus;
}

// ── Return history (GET /returns) ─────────────────────────────────────────────

export interface ReturnSummary {
  saleReturnId: string;
  originalSaleId: string;
  invoiceNumber: string;
  returnDate: string;
  status: ReturnStatus;
  isExchange: boolean;
  totalRefundableAmount: number;
  /** C4 P1-E: Confirmed refunds only. */
  refundedAmount?: number;
  /** C4 P1-E: a UPI refund here is recorded but not yet confirmed or failed. */
  hasPendingConfirmation?: boolean;
  refundMode?: string;
  returnReason: string;
  itemCount: number;
}

export interface ReturnHistoryResponse {
  returns: ReturnSummary[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

export interface ReturnHistoryParams {
  fromDate?: string;
  toDate?: string;
  invoiceNumber?: string;
  status?: ReturnStatus;
  page?: number;
  pageSize?: number;
}
