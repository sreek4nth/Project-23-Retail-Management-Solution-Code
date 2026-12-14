import apiClient from '../../api/apiClient';
import type { CompleteSaleRequest, CompleteSaleResponse } from '../../types/billing';

// Recursively sort all keys at every level so the serialization is deterministic
const stableStringify = (value: any): string => {
  if (value === null || typeof value !== 'object') {
    return JSON.stringify(value);
  }
  if (Array.isArray(value)) {
    return '[' + value.map(v => stableStringify(v)).join(',') + ']';
  }
  const keys = Object.keys(value).sort();
  const pairs = keys.map(k => JSON.stringify(k) + ':' + stableStringify(value[k]));
  return '{' + pairs.join(',') + '}';
};

const buildFinancialSignature = (request: CompleteSaleRequest): string => {
  return stableStringify(request);
};

export const salesService = {
  completeSale: async (request: CompleteSaleRequest): Promise<{ data: CompleteSaleResponse }> => {
    const cartSignature = buildFinancialSignature(request);
    const storedKey = sessionStorage.getItem('pendingIdempotencyKey');

    // C2 Correction A (final): If there is an unresolved operation key,
    // REUSE IT. Do not generate a new key even if the cart changed.
    // The backend will either replay the stored response (safe) or reject
    // with operation_key_conflict (forcing manual reconciliation).
    let idempotencyKey: string;

    if (storedKey && storedKey.length > 0) {
      idempotencyKey = storedKey;
    } else {
      idempotencyKey = crypto.randomUUID();
      sessionStorage.setItem('pendingIdempotencyKey', idempotencyKey);
      sessionStorage.setItem('pendingCartSignature', cartSignature);
    }

    try {
      const response = await apiClient.post('/sales', request, {
        headers: { 'Idempotency-Key': idempotencyKey },
      });
      sessionStorage.removeItem('pendingIdempotencyKey');
      sessionStorage.removeItem('pendingCartSignature');
      return response;
    } catch (error: any) {
      if (error?.response?.status && error.response.status < 500) {
        sessionStorage.removeItem('pendingIdempotencyKey');
        sessionStorage.removeItem('pendingCartSignature');
      }
      throw error;
    }
  },

  getById: (saleId: string): Promise<{ data: CompleteSaleResponse }> =>
    apiClient.get(`/sales/${saleId}`),

  // C2 (Item 2): exposes the pending operation key so the POS page can
  // check whether a prior checkout was resolved before allowing retry.
  getPendingOperationKey: (): string | null => sessionStorage.getItem('pendingIdempotencyKey'),

  // C2 (Item 2): clears the pending key after the cashier acknowledges.
  clearPendingOperation: () => {
    sessionStorage.removeItem('pendingIdempotencyKey');
    sessionStorage.removeItem('pendingCartSignature');
  },
};
