// src/services/customer/creditLimitService.ts
// C4 final run — G-03. Thin wrappers over the existing credit-limit endpoints.
// Requesting/approving/rejecting are Owner/Manager only at the API (G-05).

import apiClient from '../../api/apiClient';
import type {
  CustomerCreditLimit,
  CreditCheckResult,
  CreditLimitRequestResult,
} from '../../types/creditLimit';

export const creditLimitService = {
  getForCustomer: async (customerId: string): Promise<CustomerCreditLimit> =>
    (await apiClient.get(`/credit-limits/${customerId}`)).data,

  // Read-only exposure/available-credit check (creditPortion 0 posts nothing).
  check: async (customerId: string, creditPortion = 0): Promise<CreditCheckResult> =>
    (await apiClient.post('/credit-sales/check', { customerId, creditPortion })).data,

  request: async (customerId: string, requestedAmount: number, notes?: string): Promise<CreditLimitRequestResult> =>
    (await apiClient.post('/credit-limits', { customerId, requestedAmount, notes })).data,

  // Manager (not the requester) enters email + PIN; the token is bound to this
  // request and this exact amount, then consumed by approve.
  approveWithPin: async (approvalId: string, approvedAmount: number, managerEmail: string, pin: string) => {
    const token = (await apiClient.post(`/credit-limits/${approvalId}/issue-token`,
      { managerEmail, pin, approvedAmount })).data as { approvalTokenId: string };
    return (await apiClient.post(`/credit-limits/${approvalId}/approve`,
      { approvalTokenId: token.approvalTokenId, approvedAmount })).data;
  },

  // W4 slice 7 (CTL-07, CTL-09): a second owner/manager approves a credit sale above the limit. The token is bound
  // on the server to this user, customer, credit amount, balance after the sale and limit (60 seconds, once).
  approveOverLimit: async (customerId: string, creditAmount: number, managerEmail: string, pin: string) =>
    (await apiClient.post('/credit-sales/approval-token', { customerId, creditAmount, managerEmail, pin })).data as
      { approvalTokenId: string; managerName: string; balanceAfterSale: number; limit: number },

  reject: async (approvalId: string, reason: string) =>
    (await apiClient.post(`/credit-limits/${approvalId}/reject`, { reason })).data,
};
