// C4 P0-6: cashier shifts. Cash postings need the caller's open shift.

export type ShiftStatus = 'Open' | 'Closed';

export interface CurrentShift {
  shiftId: string;
  storeId: string;
  // W2 slice 2a: shop and counter the shift was opened at (null before shops were used).
  shopId?: string | null;
  shopName?: string | null;
  counterId?: string | null;
  counterName?: string | null;
  openedAt: string;
  businessDate: string;
  openingFloat: number;
  status: ShiftStatus;
}

export interface OpenShiftRequest {
  openingFloat: number;
  // W2 slice 2a: required by the server once the group has shops.
  shopId?: string;
  counterId?: string;
}

export interface OpenShiftResponse {
  shiftId: string;
  storeId: string;
  cashierUserId: string;
  openedAt: string;
  businessDate: string;
  openingFloat: number;
  status: ShiftStatus;
}

export interface DenominationCount { value: number; count: number }

export interface CloseShiftRequest {
  countedCash: number;
  varianceReason?: string;
  varianceApprovalTokenId?: string;
  denominations?: DenominationCount[]; // W4 slice 5: must add up to countedCash
}

export interface CloseShiftResponse {
  shiftCloseId: string;
  version: number;
  expectedCash: number;
  countedCash: number;
  variance: number;
  businessDatesTouched: string;
  denominations?: DenominationCount[] | null;
}

export interface VarianceTokenRequest {
  managerEmail: string;
  pin: string;
  countedCash: number;
  varianceReason?: string;
}

export interface VarianceTokenResponse {
  approvalTokenId: string;
  managerName: string;
  expiresAt: string;
  expectedCash: number;
  variance: number;
}

// C4 follow-up: cash movements (PaidIn/PaidOut) and shift reopen existed on
// the backend with no frontend wiring at all (C4 review, Section C).

export type CashMovementType = 'PaidIn' | 'PaidOut';
export type CashMovementReason =
  | 'FloatAdjustment'
  | 'MiscDeposit'
  | 'MiscWithdrawal'
  | 'SupplierPayment'
  | 'PettyExpense'
  | 'Other';

export interface RecordCashMovementRequest {
  type:         CashMovementType;
  reason:       CashMovementReason;
  amount:       number;
  reasonDetail?: string;
}

export interface RecordCashMovementResponse {
  cashMovementId:   string;
  shiftId:          string;
  type:             CashMovementType;
  reason:           CashMovementReason;
  amount:           number;
  reasonDetail?:    string;
  businessDate:     string;
  occurredAt:       string;
  recordedByUserId: string;
}

export interface RequestReopenTokenRequest {
  managerEmail: string;
  pin:          string;
  reason:       string;
}

export interface RequestReopenTokenResponse {
  approvalTokenId: string;
  managerName:     string;
  expiresAt:       string;
}

export interface ReopenShiftRequest {
  reason:                string;
  reopenApprovalTokenId: string;
}

export interface ReopenShiftResponse {
  shiftId:   string;
  status:    ShiftStatus;
  reopenedAt: string;
}
