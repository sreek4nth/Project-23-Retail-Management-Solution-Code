import apiClient from '../../api/apiClient';
import type { SyncRunResult } from '../../types/integrations';

export const integrationSyncService = {

  syncProducts: async (providerId: string): Promise<SyncRunResult> => {
    const response = await apiClient.post(`/integrations/${providerId}/sync/products`);
    return response.data;
  },

  syncInventory: async (providerId: string): Promise<SyncRunResult> => {
    const response = await apiClient.post(`/integrations/${providerId}/sync/inventory`);
    return response.data;
  },

  syncOrders: async (providerId: string, since?: string): Promise<SyncRunResult> => {
    const response = await apiClient.post(`/integrations/${providerId}/sync/orders`, null, {
      params: since ? { since } : undefined,
    });
    return response.data;
  },
};
