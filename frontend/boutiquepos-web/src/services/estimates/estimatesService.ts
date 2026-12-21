// W2 slice 6a: estimates API.
import apiClient from '../../api/apiClient';
import type { Estimate, PagedEstimates, SaveEstimateRequest, EstimateStatus } from '../../types/estimates';

export const estimatesService = {
  list: (params: { search?: string; status?: EstimateStatus; page?: number; pageSize?: number }) =>
    apiClient.get<PagedEstimates>('/estimates', { params }),
  get: (id: string) => apiClient.get<Estimate>(`/estimates/${id}`),
  create: (request: SaveEstimateRequest) => apiClient.post<Estimate>('/estimates', request),
  update: (id: string, request: SaveEstimateRequest) => apiClient.put<Estimate>(`/estimates/${id}`, request),
  clone: (id: string) => apiClient.post<Estimate>(`/estimates/${id}/clone`),
  cancel: (id: string, expectedVersion: number) =>
    apiClient.post<Estimate>(`/estimates/${id}/cancel`, null, { params: { expectedVersion } }),
};

export const ESTIMATE_STATUS_TEXT: Record<EstimateStatus, string> = {
  Draft: 'Draft',
  PartlyConverted: 'Partly converted',
  Converted: 'Converted',
  Cancelled: 'Cancelled',
};
