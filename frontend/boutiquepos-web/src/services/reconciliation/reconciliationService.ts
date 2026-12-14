// src/services/reconciliation/reconciliationService.ts
// C4 follow-up: GET /api/reconciliation/daily had no frontend caller at all.
import apiClient from '../../api/apiClient';
import type { DailyReconciliationReport } from '../../types/reconciliation';

export interface DailyReconciliationParams {
  businessDate: string; // yyyy-MM-dd
  storeId:      string;
}

export const reconciliationService = {
  getDaily: async (params: DailyReconciliationParams): Promise<DailyReconciliationReport> => {
    const { data } = await apiClient.get<DailyReconciliationReport>('/reconciliation/daily', { params });
    return data;
  },
};
