// src/services/damagedStock/damagedStockService.ts
import apiClient from '../../api/apiClient';
import type {
  RequestDamagedStockTokenRequest,
  RequestDamagedStockTokenResponse,
  DisposeStockRequest,
  DisposeStockResponse,
} from '../../types/damagedStock';

export const damagedStockService = {
  // POST /api/damaged-stock/approval-token - only needed for transitions that
  // require manager approval (Sellable->Quarantined, any ->WrittenOff, any
  // ->Sellable). Callers should only request one when DisposeStock_Handler
  // would actually ask for it; the issuer itself refuses other transitions.
  requestApprovalToken: async (
    req: RequestDamagedStockTokenRequest
  ): Promise<RequestDamagedStockTokenResponse> => {
    const { data } = await apiClient.post<RequestDamagedStockTokenResponse>(
      '/damaged-stock/approval-token', req
    );
    return data;
  },

  // POST /api/damaged-stock/dispose
  dispose: async (req: DisposeStockRequest): Promise<DisposeStockResponse> => {
    const { data } = await apiClient.post<DisposeStockResponse>('/damaged-stock/dispose', req);
    return data;
  },
};
