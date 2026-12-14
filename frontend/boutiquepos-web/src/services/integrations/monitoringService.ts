import apiClient from '../../api/apiClient';
import type {
  IntegrationSyncLogItem,
  IntegrationErrorLogItem,
  SyncLogSearchParams,
  ErrorLogSearchParams,
} from '../../types/integrations';

export const monitoringService = {

  getSyncLogs: async (params?: SyncLogSearchParams): Promise<IntegrationSyncLogItem[]> => {
    const response = await apiClient.get('/integrations/sync-logs', { params });
    return response.data;
  },

  getErrorLogs: async (params?: ErrorLogSearchParams): Promise<IntegrationErrorLogItem[]> => {
    const response = await apiClient.get('/integrations/error-logs', { params });
    return response.data;
  },

  retryError: async (errorLogId: string): Promise<{ success: boolean; message: string }> => {
    const response = await apiClient.post(`/integrations/error-logs/${errorLogId}/retry`);
    return response.data;
  },
};
