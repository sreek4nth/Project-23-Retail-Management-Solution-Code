import apiClient from '../../api/apiClient';
import type {
  SupplierListItem,
  SupplierDetail,
  SupplierFormData,
  SupplierPurchaseHistoryItem,
  SupplierSearchParams,
  RecordSupplierPaymentInput,
  RecordSupplierPaymentResult,
  SupplierOpenBills,
  SupplierPaymentItem,
} from '../../types/supplier';

export const supplierService = {

  getAll: async (params?: SupplierSearchParams): Promise<SupplierListItem[]> => {
    const response = await apiClient.get('/suppliers', { params });
    return response.data;
  },

  getById: async (supplierId: string): Promise<SupplierDetail> => {
    const response = await apiClient.get(`/suppliers/${supplierId}`);
    return response.data;
  },

  create: async (data: SupplierFormData): Promise<SupplierListItem> => {
    const response = await apiClient.post('/suppliers', data);
    return response.data;
  },

  update: async (supplierId: string, data: SupplierFormData): Promise<SupplierListItem> => {
    const response = await apiClient.put(`/suppliers/${supplierId}`, data);
    return response.data;
  },

  deactivate: async (supplierId: string): Promise<void> => {
    await apiClient.put(`/suppliers/${supplierId}/deactivate`);
  },

  getPurchaseHistory: async (supplierId: string): Promise<SupplierPurchaseHistoryItem[]> => {
    const response = await apiClient.get(`/suppliers/${supplierId}/purchase-history`);
    return response.data;
  },

  // ─── Supplier Payments (C4 Step 2) ─────────────────────────────────────────
  // Posts against /api/supplier-payments, a separate controller from /suppliers.

  // idempotencyKey (G-11): sent as the Idempotency-Key header. The caller keeps
  // the same key for retries of one payment attempt, so a retry after a lost
  // response replays instead of recording a second payment.
  recordPayment: async (
    data: RecordSupplierPaymentInput,
    idempotencyKey?: string
  ): Promise<RecordSupplierPaymentResult> => {
    const response = await apiClient.post('/supplier-payments', data,
      idempotencyKey ? { headers: { 'Idempotency-Key': idempotencyKey } } : undefined);
    return response.data;
  },

  // W4 slice 3 (NR-17; G-19): open bills in the current shop's books, payments made, and reversing one.
  getOpenBills: async (supplierId: string, shopId?: string | null): Promise<SupplierOpenBills> =>
    (await apiClient.get(`/supplier-payments/supplier/${supplierId}/open-bills`, shopId ? { params: { shopId } } : undefined)).data,

  getPayments: async (supplierId: string): Promise<SupplierPaymentItem[]> =>
    (await apiClient.get(`/supplier-payments/supplier/${supplierId}`)).data,

  reversePayment: async (supplierPaymentId: string, reason: string): Promise<SupplierPaymentItem> =>
    (await apiClient.post(`/supplier-payments/${supplierPaymentId}/reverse`, { reason })).data,
};