// C4 P0-6: shift endpoints used by the till.
import apiClient from '../../api/apiClient';
import type {
  CurrentShift,
  OpenShiftRequest,
  OpenShiftResponse,
  CloseShiftRequest,
  CloseShiftResponse,
  VarianceTokenRequest,
  VarianceTokenResponse,
  RecordCashMovementRequest,
  RecordCashMovementResponse,
  RequestReopenTokenRequest,
  RequestReopenTokenResponse,
  ReopenShiftRequest,
  ReopenShiftResponse,
} from '../../types/shifts';

export const shiftsService = {
  // GET /api/shifts/current - 204 (null) when the caller has no open shift.
  getCurrent: async (): Promise<CurrentShift | null> => {
    const res = await apiClient.get<CurrentShift | ''>('/shifts/current');
    return res.status === 204 || !res.data ? null : (res.data as CurrentShift);
  },

  // POST /api/shifts - opens the caller's own shift (store is the shop's store).
  open: async (req: OpenShiftRequest): Promise<OpenShiftResponse> => {
    const { data } = await apiClient.post<OpenShiftResponse>('/shifts', req);
    return data;
  },

  // POST /api/shifts/{id}/close - blind count; the response reveals the variance.
  close: async (shiftId: string, req: CloseShiftRequest): Promise<CloseShiftResponse> => {
    const { data } = await apiClient.post<CloseShiftResponse>(`/shifts/${shiftId}/close`, req);
    return data;
  },

  // POST /api/shifts/{id}/variance-token - manager PIN approval for a large variance.
  requestVarianceToken: async (shiftId: string, req: VarianceTokenRequest): Promise<VarianceTokenResponse> => {
    const { data } = await apiClient.post<VarianceTokenResponse>(`/shifts/${shiftId}/variance-token`, req);
    return data;
  },

  // C4 follow-up: PaidIn/PaidOut and reopen existed on the backend with no
  // frontend wiring at all.

  // POST /api/shifts/{id}/cash-movements
  recordCashMovement: async (shiftId: string, req: RecordCashMovementRequest): Promise<RecordCashMovementResponse> => {
    const { data } = await apiClient.post<RecordCashMovementResponse>(`/shifts/${shiftId}/cash-movements`, req);
    return data;
  },

  // POST /api/shifts/{id}/reopen-token - manager PIN approval to reopen a closed shift.
  requestReopenToken: async (shiftId: string, req: RequestReopenTokenRequest): Promise<RequestReopenTokenResponse> => {
    const { data } = await apiClient.post<RequestReopenTokenResponse>(`/shifts/${shiftId}/reopen-token`, req);
    return data;
  },

  // POST /api/shifts/{id}/reopen
  reopen: async (shiftId: string, req: ReopenShiftRequest): Promise<ReopenShiftResponse> => {
    const { data } = await apiClient.post<ReopenShiftResponse>(`/shifts/${shiftId}/reopen`, req);
    return data;
  },
};
