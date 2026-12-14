import apiClient from '../../api/apiClient';
import type {
  ProductMapping,
  CreateProductMappingFormData,
  UpdateProductMappingFormData,
} from '../../types/integrations';

export const productMappingService = {

  getAll: async (providerId: string): Promise<ProductMapping[]> => {
    const response = await apiClient.get(`/integrations/${providerId}/mappings/products`);
    return response.data;
  },

  create: async (providerId: string, data: CreateProductMappingFormData): Promise<ProductMapping> => {
    const response = await apiClient.post(`/integrations/${providerId}/mappings/products`, data);
    return response.data;
  },

  update: async (mappingId: string, data: UpdateProductMappingFormData): Promise<ProductMapping> => {
    const response = await apiClient.put(`/integrations/mappings/products/${mappingId}`, data);
    return response.data;
  },
};
