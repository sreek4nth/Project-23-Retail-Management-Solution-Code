// W5.1-3 (W5.1-03): measured server posting times per operation type (owner / manager).
import apiClient from '../../api/apiClient';

export interface OperationTimingRow {
  operationType: string; typeName: string; attempts: number; posted: number; failed: number; pending: number;
  uncertain: number; retried: number; timed: number; p50Ms: number | null; p95Ms: number | null; maxMs: number | null;
}
export interface OperationTimings {
  from: string; to: string; rows: OperationTimingRow[]; truncated: boolean; limitedToYourShops: boolean; basis: string; target: string;
}

export const timingsService = {
  get: (range: { from?: string; to?: string }) => apiClient.get<OperationTimings>('/operations/timings', { params: range }),
};
