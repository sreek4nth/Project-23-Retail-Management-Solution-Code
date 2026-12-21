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
} from '../../types/supplierBill';

export const pendingSupplierBillKey = (supplierId: string, billNumber: string) =>
  `p23.pendingSupplierBillKey.${supplierId}.${billNumber.trim()}`;

export const supplierBillService = {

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
