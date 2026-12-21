// src/services/supplierBills/supplierBillService.ts
// C4 Step 2 — posts against /api/supplier-bills.

import apiClient from '../../api/apiClient';
import type {
  PostSupplierBillInput,
  PostSupplierBillResult,
  IssueSupplierBillDiscrepancyTokenResult,
  ApproveSupplierBillDiscrepancyResult,
  SupplierBillListItem,
  SupplierBillCosting,
  SupplierBillSettlement,
  SupplierCashDiscountResult,
  SupplierTerms,
} from '../../types/supplierBill';

// W3 slice 4: one pending key per action; after a lost answer (network error or 5xx) the retry reuses
// it so the server replays instead of counting twice; success or a refusal (4xx) clears it.
async function withKey<T>(storageKey: string, send: (key: string) => Promise<T>): Promise<T> {
  const stored = sessionStorage.getItem(storageKey);
  const key = stored && stored.length > 0 ? stored : crypto.randomUUID();
  if (!stored) sessionStorage.setItem(storageKey, key);
  try {
    const result = await send(key);
    sessionStorage.removeItem(storageKey);
    return result;
  } catch (error: any) {
    if (error?.response?.status && error.response.status < 500) sessionStorage.removeItem(storageKey);
    throw error;
  }
}

export const pendingSupplierBillKey = (supplierId: string, billNumber: string) =>
  `p23.pendingSupplierBillKey.${supplierId}.${billNumber.trim()}`;

export const supplierBillService = {

  // W3 slice 4: terms, cash discount, reversal and settlement.
  getTerms: async (supplierId: string): Promise<SupplierTerms> =>
    (await apiClient.get(`/suppliers/${supplierId}/terms`)).data,
  setTerms: async (supplierId: string, terms: Omit<SupplierTerms, 'supplierId'>): Promise<SupplierTerms> =>
    (await apiClient.put(`/suppliers/${supplierId}/terms`, terms)).data,
  getSettlement: async (supplierBillId: string): Promise<SupplierBillSettlement> =>
    (await apiClient.get(`/supplier-bills/${supplierBillId}/settlement`)).data,
  postCashDiscount: (supplierBillId: string, data: { discountDate: string; amount: number; reference?: string }) =>
    withKey<SupplierCashDiscountResult>(`p23.pendingCashDiscountKey.${supplierBillId}`, async (key) =>
      (await apiClient.post(`/supplier-bills/${supplierBillId}/cash-discount`, data, { headers: { 'Idempotency-Key': key } })).data),
  reverseCashDiscount: (cashDiscountId: string, reason: string) =>
    withKey<SupplierCashDiscountResult>(`p23.pendingCashDiscountReversalKey.${cashDiscountId}`, async (key) =>
      (await apiClient.post(`/supplier-bills/cash-discounts/${cashDiscountId}/reverse`, { reason }, { headers: { 'Idempotency-Key': key } })).data),

  // W3 slice 3: costing worksheet (read only).
  getCosting: async (supplierBillId: string): Promise<SupplierBillCosting> => {
    const response = await apiClient.get(`/supplier-bills/${supplierBillId}/costing`);
    return response.data;
  },

  // GET /api/supplier-bills?supplierId= — read-only list (G-08).
  getForSupplier: async (supplierId: string): Promise<SupplierBillListItem[]> => {
    const response = await apiClient.get('/supplier-bills', { params: { supplierId } });
    return response.data;
  },

  // W3 slice 2: sent with an Idempotency-Key, one pending key per supplier bill number; after a lost
  // answer the retry reuses it (the server replays); success or a refusal (4xx) clears it.
  postBill: async (data: PostSupplierBillInput): Promise<PostSupplierBillResult> => {
    const storageKey = pendingSupplierBillKey(data.supplierId, data.billNumber);
    const stored = sessionStorage.getItem(storageKey);
    const key = stored && stored.length > 0 ? stored : crypto.randomUUID();
    if (!stored) sessionStorage.setItem(storageKey, key);
    try {
      const response = await apiClient.post('/supplier-bills', data, { headers: { 'Idempotency-Key': key } });
      sessionStorage.removeItem(storageKey);
      return response.data;
    } catch (error: any) {
      if (error?.response?.status && error.response.status < 500) sessionStorage.removeItem(storageKey);
      throw error;
    }
  },

  issueDiscrepancyToken: async (
    supplierBillLineItemId: string,
    managerEmail: string,
    pin: string
  ): Promise<IssueSupplierBillDiscrepancyTokenResult> => {
    const response = await apiClient.post('/supplier-bills/issue-discrepancy-token', {
      supplierBillLineItemId,
      managerEmail,
      pin,
    });
    return response.data;
  },

  approveDiscrepancy: async (
    supplierBillLineItemId: string,
    approvalTokenId: string
  ): Promise<ApproveSupplierBillDiscrepancyResult> => {
    const response = await apiClient.post('/supplier-bills/approve-discrepancy', {
      supplierBillLineItemId,
      approvalTokenId,
    });
    return response.data;
  },
};
