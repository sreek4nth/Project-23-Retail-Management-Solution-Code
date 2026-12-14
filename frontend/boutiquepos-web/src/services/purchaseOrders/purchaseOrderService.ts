import apiClient from '../../api/apiClient';
import type {
  PurchaseOrderListItem,
  PurchaseOrderDetail,
  PurchaseOrderFormData,
  PurchaseOrderSearchParams,
  PurchaseOrderReconciliation,
} from '../../types/purchaseOrder';
import type { AuditLogResponse } from '../../types/gst';

export const purchaseOrderService = {

  getAll: async (params?: PurchaseOrderSearchParams): Promise<PurchaseOrderListItem[]> => {
    const response = await apiClient.get('/purchase-orders', { params });
    return response.data;
  },

  getById: async (purchaseOrderId: string): Promise<PurchaseOrderDetail> => {
    const response = await apiClient.get(`/purchase-orders/${purchaseOrderId}`);
    return response.data;
  },

  create: async (data: PurchaseOrderFormData): Promise<PurchaseOrderDetail> => {
    const response = await apiClient.post('/purchase-orders', data);
    return response.data;
  },

  update: async (purchaseOrderId: string, data: PurchaseOrderFormData): Promise<PurchaseOrderDetail> => {
    const response = await apiClient.put(`/purchase-orders/${purchaseOrderId}`, data);
    return response.data;
  },

  submit: async (purchaseOrderId: string): Promise<void> => {
    await apiClient.post(`/purchase-orders/${purchaseOrderId}/submit`);
  },

  approve: async (purchaseOrderId: string): Promise<void> => {
    await apiClient.post(`/purchase-orders/${purchaseOrderId}/approve`);
  },

  cancel: async (purchaseOrderId: string, cancellationReason?: string): Promise<void> => {
    await apiClient.post(`/purchase-orders/${purchaseOrderId}/cancel`, { cancellationReason });
  },

  getReconciliation: async (purchaseOrderId: string): Promise<PurchaseOrderReconciliation> => {
    const response = await apiClient.get(`/purchase-orders/${purchaseOrderId}/reconciliation`);
    return response.data;
  },

  getAuditTrail: async (purchaseOrderId: string): Promise<AuditLogResponse> => {
    const response = await apiClient.get(`/purchase-orders/${purchaseOrderId}/audit-trail`);
    return response.data;
  },
};
