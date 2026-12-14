import apiClient from '../../api/apiClient';
import type { Product, ProductFormData } from '../../types/catalog';

const BASE = '/products';

export const productService = {
  getAll: (params?: {
    isActive?: boolean;
    categoryId?: string;
    brandId?: string;
  }): Promise<{ data: Product[] }> =>
    apiClient.get(BASE, { params }),

  getById: (id: string): Promise<{ data: Product }> =>
    apiClient.get(`${BASE}/${id}`),

  create: (data: ProductFormData): Promise<{ data: Product }> =>
    apiClient.post(BASE, data),

  update: (id: string, data: ProductFormData): Promise<{ data: Product }> =>
    apiClient.put(`${BASE}/${id}`, data),

  deactivate: (id: string): Promise<void> =>
    apiClient.delete(`${BASE}/${id}`),
};