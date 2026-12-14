import apiClient from '../../api/apiClient';
import type { AddStockEntryRequest, AddStockEntryResponse } from '../../types/inventory';

export const stockEntryService = {
  addStockEntry: async (data: AddStockEntryRequest): Promise<AddStockEntryResponse> => {
    const response = await apiClient.post<AddStockEntryResponse>('/stock-entries', data);
    return response.data;
  },
};
