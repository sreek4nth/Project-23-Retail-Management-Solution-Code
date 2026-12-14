import apiClient from '../../api/apiClient';
import type {
  GoodsReceiptFormData,
  GoodsReceiptCreateResult,
  GoodsReceiptListItem,
  GoodsReceiptDetail,
} from '../../types/goodsReceipt';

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
    const response = await apiClient.post(`/purchase-orders/${purchaseOrderId}/goods-receipts`, data);
    return response.data;
  },
};
