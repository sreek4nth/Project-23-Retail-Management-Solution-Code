import apiClient from '../../api/apiClient';
import type {
  LowStockConfig,
  SetLowStockConfigRequest,
  SetLowStockConfigResponse,
} from '../../types/inventory';

export const lowStockConfigService = {
  getConfig: async (variantId: string): Promise<LowStockConfig> => {
    const response = await apiClient.get<LowStockConfig>(`/low-stock-config/${variantId}`);
    return response.data;
  },

  setConfig: async (
    variantId: string,
    data: SetLowStockConfigRequest,
  ): Promise<SetLowStockConfigResponse> => {
    const response = await apiClient.put<SetLowStockConfigResponse>(
      `/low-stock-config/${variantId}`,
      data,
    );
    return response.data;
  },
};
