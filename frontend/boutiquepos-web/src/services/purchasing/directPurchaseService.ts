// W3 slice 2: posts a direct purchase with an Idempotency-Key. After a lost answer (network error or
// 5xx) the retry reuses the key, so the server replays instead of adding stock and payable again.
import apiClient from '../../api/apiClient';
import type { DirectPurchaseRequest, DirectPurchaseResult } from '../../types/directPurchase';

export const PENDING_DIRECT_PURCHASE_KEY = 'p23.pendingDirectPurchaseKey';

export const directPurchaseService = {
  post: async (request: DirectPurchaseRequest): Promise<DirectPurchaseResult> => {
    const stored = sessionStorage.getItem(PENDING_DIRECT_PURCHASE_KEY);
    const key = stored && stored.length > 0 ? stored : crypto.randomUUID();
    if (!stored) sessionStorage.setItem(PENDING_DIRECT_PURCHASE_KEY, key);
    try {
      const { data } = await apiClient.post<DirectPurchaseResult>('/direct-purchases', request, { headers: { 'Idempotency-Key': key } });
      sessionStorage.removeItem(PENDING_DIRECT_PURCHASE_KEY);
      return data;
    } catch (error: any) {
      if (error?.response?.status && error.response.status < 500) sessionStorage.removeItem(PENDING_DIRECT_PURCHASE_KEY);
      throw error;
    }
  },
};
