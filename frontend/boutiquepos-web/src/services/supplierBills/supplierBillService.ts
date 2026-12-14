// src/services/supplierBills/supplierBillService.ts
// C4 Step 2 — posts against /api/supplier-bills.

import apiClient from '../../api/apiClient';
import type {
  PostSupplierBillInput,
  PostSupplierBillResult,
  IssueSupplierBillDiscrepancyTokenResult,
  ApproveSupplierBillDiscrepancyResult,
  SupplierBillListItem,
} from '../../types/supplierBill';

export const supplierBillService = {

  // GET /api/supplier-bills?supplierId= — read-only list (G-08).
  getForSupplier: async (supplierId: string): Promise<SupplierBillListItem[]> => {
    const response = await apiClient.get('/supplier-bills', { params: { supplierId } });
    return response.data;
  },

  postBill: async (data: PostSupplierBillInput): Promise<PostSupplierBillResult> => {
    const response = await apiClient.post('/supplier-bills', data);
    return response.data;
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
