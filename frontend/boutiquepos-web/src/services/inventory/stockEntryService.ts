import apiClient from '../../api/apiClient';
import type { AddStockEntryRequest, AddStockEntryResponse } from '../../types/inventory';

// W6-0a (GAP-W6-003): every stock entry is sent with an operation key. The same entry sent again (after a lost
// answer, a server error or a second press) uses the same key, so the server returns the first entry and adds no
// stock. The key is kept until the server answers with a result or refuses the request; a changed entry gets a new key.
const PENDING = 'pendingStockEntry';

const fingerprintOf = (data: AddStockEntryRequest) => JSON.stringify(data);

function keyFor(fp: string): string {
  try {
    const stored = JSON.parse(sessionStorage.getItem(PENDING) ?? 'null') as { fp: string; key: string } | null;
    if (stored && stored.fp === fp && stored.key) return stored.key;
  } catch { /* unreadable: start again */ }
  const key = crypto.randomUUID();
  try { sessionStorage.setItem(PENDING, JSON.stringify({ fp, key })); } catch { /* storage unavailable: key lives for this call */ }
  return key;
}

function clearPending() {
  try { sessionStorage.removeItem(PENDING); } catch { /* ignore */ }
}

export const stockEntryService = {
  addStockEntry: async (data: AddStockEntryRequest): Promise<AddStockEntryResponse> => {
    const key = keyFor(fingerprintOf(data));
    try {
      const response = await apiClient.post<AddStockEntryResponse>('/stock-entries', data,
        { headers: { 'Idempotency-Key': key } });
      clearPending();
      return response.data;
    } catch (error: any) {
      // A refusal (4xx) is final for this request; no answer or a server error keeps the key for the retry.
      if (error?.response?.status && error.response.status < 500) clearPending();
      throw error;
    }
  },
};
