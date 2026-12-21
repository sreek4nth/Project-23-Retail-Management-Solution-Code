// src/services/returns/returnsService.ts
// Phase 5 — Returns, Exchanges & Refunds

import apiClient from '../../api/apiClient';

// sessionStorage key for an exchange whose outcome is not yet known.
export const PENDING_EXCHANGE_KEY = 'pendingExchangeIdempotencyKey';
// W2 slice 2b (GAP-W2-003): returns now need an Idempotency-Key too.
export const PENDING_RETURN_KEY = 'pendingReturnIdempotencyKey';
import type {
  ReturnableItemsResponse,
  ProcessReturnRequest,
  ReturnItemInput,
  ProcessReturnResponse,
  ProcessExchangeRequest,
  ProcessExchangeResponse,
  RecordRefundRequest,
  RecordRefundResponse,
  ReturnDetail,
  ReturnHistoryResponse,
  ReturnHistoryParams,
  ReturnQuote,
  ReturnApprovalTokenRequest,
  ReturnApprovalTokenResponse,
  SettleReturnRequest,
  SettleReturnResponse,
  ResolveUnknownRefundRequest,
  ResolveUnknownRefundResponse,
  ConfirmUpiRefundRequest,
  ConfirmUpiRefundResponse,
} from '../../types/returns';

export const returnsService = {
  // GET /api/returns/invoice/{saleId}/items
  getReturnableItems: async (saleId: string): Promise<ReturnableItemsResponse> => {
    const { data } = await apiClient.get<ReturnableItemsResponse>(
      `/returns/invoice/${saleId}/items`
    );
    return data;
  },

  // POST /api/returns
  // W2 slice 2b (GAP-W2-003): same retry rule as processExchange - reuse an unresolved key
  // on retry; clear it on success or a definite (<500) refusal; keep it on 5xx/network
  // failure so a retry after a lost response replays instead of posting a second return.
  processReturn: async (request: ProcessReturnRequest): Promise<ProcessReturnResponse> => {
    const storedKey = sessionStorage.getItem(PENDING_RETURN_KEY);
    const idempotencyKey = storedKey && storedKey.length > 0 ? storedKey : crypto.randomUUID();
    if (!storedKey) sessionStorage.setItem(PENDING_RETURN_KEY, idempotencyKey);

    try {
      const { data } = await apiClient.post<ProcessReturnResponse>('/returns', request, {
        headers: { 'Idempotency-Key': idempotencyKey },
      });
      sessionStorage.removeItem(PENDING_RETURN_KEY);
      return data;
    } catch (error: any) {
      if (error?.response?.status && error.response.status < 500) {
        sessionStorage.removeItem(PENDING_RETURN_KEY);
      }
      throw error;
    }
  },

  // POST /api/returns/exchange
  // C4 runbook Step 5.4: the backend accepts an Idempotency-Key header for
  // exchanges (ReturnsController.ProcessExchange, A03) but this call did not
  // send one, so a lost-response retry from the normal UI was unprotected.
  // Mirrors salesService.completeSale: reuse an unresolved key on retry; clear
  // it on success or on a definite (<500) rejection; keep it on 5xx/network
  // failure so the retry replays instead of posting a second exchange.
  // Uses its own storage key so it never collides with a pending sale.
  processExchange: async (request: ProcessExchangeRequest): Promise<ProcessExchangeResponse> => {
    const storedKey = sessionStorage.getItem(PENDING_EXCHANGE_KEY);
    const idempotencyKey = storedKey && storedKey.length > 0 ? storedKey : crypto.randomUUID();
    if (!storedKey) sessionStorage.setItem(PENDING_EXCHANGE_KEY, idempotencyKey);

    try {
      const { data } = await apiClient.post<ProcessExchangeResponse>('/returns/exchange', request, {
        headers: { 'Idempotency-Key': idempotencyKey },
      });
      sessionStorage.removeItem(PENDING_EXCHANGE_KEY);
      return data;
    } catch (error: any) {
      if (error?.response?.status && error.response.status < 500) {
        sessionStorage.removeItem(PENDING_EXCHANGE_KEY);
      }
      throw error;
    }
  },

  // POST /api/returns/{returnId}/refund
  recordRefund: async (
    returnId: string,
    request: RecordRefundRequest
  ): Promise<RecordRefundResponse> => {
    const { data } = await apiClient.post<RecordRefundResponse>(
      `/returns/${returnId}/refund`,
      request
    );
    return data;
  },

  // C4 - POST /api/returns/quote : exact server-computed refund for a selection
  getReturnQuote: async (originalSaleId: string, items: ReturnItemInput[]): Promise<ReturnQuote> => {
    const { data } = await apiClient.post<ReturnQuote>('/returns/quote', { originalSaleId, items });
    return data;
  },

  // C4 - POST /api/returns/approval-token : manager PIN for a return above the cashier limit
  requestReturnApprovalToken: async (
    request: ReturnApprovalTokenRequest
  ): Promise<ReturnApprovalTokenResponse> => {
    const { data } = await apiClient.post<ReturnApprovalTokenResponse>('/returns/approval-token', request);
    return data;
  },

  // C4 - POST /api/returns/{returnId}/settle : pay out every pending line for its reserved amount
  settleReturn: async (returnId: string, request: SettleReturnRequest): Promise<SettleReturnResponse> => {
    const { data } = await apiClient.post<SettleReturnResponse>(`/returns/${returnId}/settle`, request);
    return data;
  },

  // C4 manager-only resolution of an Unknown refund reservation
  resolveUnknownRefund: async (
    request: ResolveUnknownRefundRequest
  ): Promise<ResolveUnknownRefundResponse> => {
    const { data } = await apiClient.post<ResolveUnknownRefundResponse>(
      '/returns/resolve-refund',
      request
    );
    return data;
  },
  // C4 P1-E manager-only confirmation of a PendingConfirmation UPI refund
  confirmUpiRefund: async (
    request: ConfirmUpiRefundRequest
  ): Promise<ConfirmUpiRefundResponse> => {
    const { data } = await apiClient.post<ConfirmUpiRefundResponse>(
      '/returns/confirm-upi-refund',
      request
    );
    return data;
  },

  // GET /api/returns/{id}
  getReturnById: async (id: string): Promise<ReturnDetail> => {
    const { data } = await apiClient.get<ReturnDetail>(`/returns/${id}`);
    return data;
  },

  // GET /api/returns
  getReturnHistory: async (params?: ReturnHistoryParams): Promise<ReturnHistoryResponse> => {
    const { data } = await apiClient.get<ReturnHistoryResponse>('/returns', { params });
    return data;
  },
};
