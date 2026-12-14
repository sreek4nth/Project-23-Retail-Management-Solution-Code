import apiClient from '../../api/apiClient';
import type {
  AdjustStockRequest ,
  AdjustStockResponse,
  CurrentStockItem,
  InventoryValuation,
  LedgerEntry,
  LowStockItem,
} from '../../types/inventory';

// Local types for the low-stock threshold config endpoints — not added to the
// shared types/inventory.ts file since only this service needs them right now.
export interface LowStockConfigResponse {
  id: string;
  productVariantId: string;
  thresholdQuantity: number;
  isNew?: boolean;
  updatedAt: string;
}

export const inventoryService = {
  getCurrentStock: async (params?: {
    productVariantId?: string;
    productId?: string;
  }): Promise<CurrentStockItem[]> => {
    const response = await apiClient.get<CurrentStockItem[]>('/inventory/current-stock', {
      params,
    });
    return response.data;
  },

  getLedger: async (params?: {
    productVariantId?: string;
    fromDate?: string;
    toDate?: string;
  }): Promise<LedgerEntry[]> => {
    const response = await apiClient.get<LedgerEntry[]>('/inventory/ledger', { params });
    return response.data;
  },

  getValuation: async (): Promise<InventoryValuation> => {
    const response = await apiClient.get<InventoryValuation>('/inventory/valuation');
    return response.data;
  },

  getLowStock: async (): Promise<LowStockItem[]> => {
    const response = await apiClient.get<LowStockItem[]>('/inventory/low-stock');
    return response.data;
  },

  adjustStock: async (data: AdjustStockRequest): Promise<AdjustStockResponse> => {
    const response = await apiClient.post<AdjustStockResponse>('/inventory/adjustments', data);
    return response.data;
  },

  // Low-stock threshold configuration — lets an owner/manager set the quantity
  // at which a variant should start appearing on the Low Stock page. Without
  // this, a variant never appears here no matter how low (or zero) its stock is.
  getLowStockConfig: async (productVariantId: string): Promise<LowStockConfigResponse | null> => {
    try {
      const response = await apiClient.get<LowStockConfigResponse>(`/low-stock-config/${productVariantId}`);
      return response.data;
    } catch (err: any) {
      if (err?.response?.status === 404) return null;
      throw err;
    }
  },

  setLowStockConfig: async (
    productVariantId: string,
    thresholdQuantity: number
  ): Promise<LowStockConfigResponse> => {
    const response = await apiClient.put<LowStockConfigResponse>(
      `/low-stock-config/${productVariantId}`,
      { productVariantId, thresholdQuantity }
    );
    return response.data;
  },
};