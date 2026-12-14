import apiClient from '../../api/apiClient';
import type {
  IntegrationProvider,
  ConfigureProviderFormData,
  TestConnectionResult,
} from '../../types/integrations';

export const integrationProviderService = {

  getAll: async (): Promise<IntegrationProvider[]> => {
    const response = await apiClient.get('/integrations/providers');
    return response.data;
  },

  configure: async (data: ConfigureProviderFormData): Promise<IntegrationProvider> => {
    const response = await apiClient.post('/integrations/providers', data);
    return response.data;
  },

  update: async (providerId: string, data: ConfigureProviderFormData): Promise<IntegrationProvider> => {
    const response = await apiClient.put(`/integrations/providers/${providerId}`, data);
    return response.data;
  },

  testConnection: async (providerId: string): Promise<TestConnectionResult> => {
    const response = await apiClient.post(`/integrations/${providerId}/test-connection`);
    return response.data;
  },
};
