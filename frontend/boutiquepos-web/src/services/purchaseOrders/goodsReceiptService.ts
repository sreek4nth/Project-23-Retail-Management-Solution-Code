import apiClient from '../../api/apiClient';
import type {
  GoodsReceiptFormData,
  GoodsReceiptCreateResult,
  GoodsReceiptListItem,
  GoodsReceiptDetail,
} from '../../types/goodsReceipt';

// W3 slice 1: one pending key per purchase order. After a lost answer (network error or 5xx) the
// retry reuses the key, so the server replays the first receipt instead of adding stock again.
// The key is cleared on success or on a definite refusal (4xx).
export const pendingReceiptKey = (purchaseOrderId: string) => `p23.pendingGoodsReceiptKey.${purchaseOrderId}`;

export const goodsReceiptService = {

  getAllForPurchaseOrder: async (purchaseOrderId: string): Promise<GoodsReceiptListItem[]> => {
    const response = await apiClient.get(`/purchase-orders/${purchaseOrderId}/goods-receipts`);
    return response.data;
  },

  getById: async (goodsReceiptId: string): Promise<GoodsReceiptDetail> => {
    const response = await apiClient.get(`/goods-receipts/${goodsReceiptId}`);
    return response.data;
  },

  create: async (
    purchaseOrderId: string,
    data: GoodsReceiptFormData
  ): Promise<GoodsReceiptCreateResult> => {
    const storageKey = pendingReceiptKey(purchaseOrderId);
    const stored = sessionStorage.getItem(storageKey);
    const key = stored && stored.length > 0 ? stored : crypto.randomUUID();
    if (!stored) sessionStorage.setItem(storageKey, key);
    try {
      const response = await apiClient.post(`/purchase-orders/${purchaseOrderId}/goods-receipts`, data,
        { headers: { 'Idempotency-Key': key } });
      sessionStorage.removeItem(storageKey);
      return response.data;
    } catch (error: any) {
      if (error?.response?.status && error.response.status < 500) sessionStorage.removeItem(storageKey);
      throw error;
    }
  },
};
