// src/types/creditLimit.ts
// C4 final run — G-03 customer credit-limit setup. Mirrors the existing backend:
// /api/credit-limits (RequestCreditLimitChange, IssueCreditLimitChangeToken,
// ApproveCreditLimitChange, RejectCreditLimitChange, GetCreditLimit) and
// /api/credit-sales/check (CheckCreditSale, used read-only for exposure).

export type CreditLimitState = 'Pending' | 'Approved' | 'Rejected' | 'Expired';

export interface CreditLimitHistoryEntry {
  id: string;
  requestedAmount: number;
  approvedAmount?: number;
  state: CreditLimitState;
  requestedAt: string;
  approvedAt?: string;
  rejectionReason?: string;
}

export interface CustomerCreditLimit {
  customerId: string;
  currentApprovedLimit?: number;
  currentApprovedAt?: string;
  history: CreditLimitHistoryEntry[];
}

export interface CreditCheckResult {
  allowed: boolean;
  reason?: string;
  creditEnabled: boolean;
  approvedLimit?: number;
  currentExposure: number;
  availableCredit: number;
  proposedCredit: number;
}

export interface CreditLimitRequestResult {
  id: string;
  customerId: string;
  requestedAmount: number;
  state: CreditLimitState;
  requestedAt: string;
  expiresAt: string;
}
