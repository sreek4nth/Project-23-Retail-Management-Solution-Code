import apiClient from '../../api/apiClient';
import type {
  ExternalOrderListItem,
  ExternalOrderDetail,
  ExternalOrderSearchParams,
} from '../../types/integrations';

export const externalOrderService = {

  getAll: async (params?: ExternalOrderSearchParams): Promise<ExternalOrderListItem[]> => {
    const response = await apiClient.get('/external-orders', { params });
    return response.data;
  },

  getById: async (externalOrderId: string): Promise<ExternalOrderDetail> => {
    const response = await apiClient.get(`/external-orders/${externalOrderId}`);
    return response.data;
  },
};
