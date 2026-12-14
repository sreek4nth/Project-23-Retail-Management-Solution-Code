// src/services/purchaseReturns/purchaseReturnService.ts
// C4 final run, G-04 — /api/purchase-returns (Owner/Manager only at the API).

import apiClient from '../../api/apiClient';
import type {
  PurchaseReturnsForReceipt,
  PostPurchaseReturnInput,
  PostPurchaseReturnResult,
} from '../../types/purchaseReturn';

export const purchaseReturnService = {
  // GET /api/purchase-returns?goodsReceiptId= — eligible quantities + posted returns.
  getForReceipt: async (goodsReceiptId: string): Promise<PurchaseReturnsForReceipt> => {
    const response = await apiClient.get('/purchase-returns', { params: { goodsReceiptId } });
    return response.data;
  },

  // POST /api/purchase-returns — the Idempotency-Key lets a retried click replay
  // the first result instead of returning the goods twice.
  post: async (data: PostPurchaseReturnInput, idempotencyKey: string): Promise<PostPurchaseReturnResult> => {
    const response = await apiClient.post('/purchase-returns', data, {
      headers: { 'Idempotency-Key': idempotencyKey },
    });
    return response.data;
  },
};
