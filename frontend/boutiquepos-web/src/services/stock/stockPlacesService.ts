// W2 slice 8a/8b (NR-14): stock by place and stock transfers.
import apiClient from '../../api/apiClient';
import type { PostStockTransferRequest, StockAtPlace, StockLocationKind, StockPlace, StockTransfer } from '../../types/stockPlaces';

export const PENDING_TRANSFER_KEY = 'p23.pendingTransferKey';

// A place in one select value: "Shop:<id>" / "Godown:<id>".
export const placeValue = (p: { kind: StockLocationKind; locationId: string }) => `${p.kind}:${p.locationId}`;
export function parsePlace(value: string): { kind: StockLocationKind; locationId: string } | null {
  const [kind, locationId] = value.split(':');
  return (kind === 'Shop' || kind === 'Godown') && locationId ? { kind, locationId } : null;
}

export const stockPlacesService = {
  places: () => apiClient.get<StockPlace[]>('/stock-places'),
  stockAt: (kind: StockLocationKind, id: string, params: { search?: string; page?: number; pageSize?: number }) =>
    apiClient.get<StockAtPlace>(`/stock-places/${kind}/${id}/stock`, { params }),
  transfers: (params: { page?: number; pageSize?: number }) =>
    apiClient.get<{ items: StockTransfer[]; totalCount: number; page: number; pageSize: number }>('/stock-transfers', { params }),

  // Same retry rule as returns: reuse an unresolved key after a lost answer (5xx / network) so the
  // retry replays instead of moving stock twice; clear it on success or a definite refusal.
  postTransfer: async (request: PostStockTransferRequest): Promise<StockTransfer> => {
    const stored = sessionStorage.getItem(PENDING_TRANSFER_KEY);
    const key = stored && stored.length > 0 ? stored : crypto.randomUUID();
    if (!stored) sessionStorage.setItem(PENDING_TRANSFER_KEY, key);
    try {
      const { data } = await apiClient.post<StockTransfer>('/stock-transfers', request, { headers: { 'Idempotency-Key': key } });
      sessionStorage.removeItem(PENDING_TRANSFER_KEY);
      return data;
    } catch (error: any) {
      if (error?.response?.status && error.response.status < 500) sessionStorage.removeItem(PENDING_TRANSFER_KEY);
      throw error;
    }
  },
};
