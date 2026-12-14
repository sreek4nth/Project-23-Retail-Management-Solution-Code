import apiClient from '../../api/apiClient';
import type { Brand, BrandFormData } from '../../types/catalog';

const BASE = '/brands';

export const brandService = {
  getAll: (isActive = true): Promise<{ data: Brand[] }> =>
    apiClient.get(BASE, { params: { isActive } }),

  getById: (id: string): Promise<{ data: Brand }> =>
    apiClient.get(`${BASE}/${id}`),

  create: (data: BrandFormData): Promise<{ data: Brand }> =>
    apiClient.post(BASE, data),

  update: (id: string, data: BrandFormData): Promise<{ data: Brand }> =>
    apiClient.put(`${BASE}/${id}`, data),

  deactivate: (id: string): Promise<void> =>
    apiClient.delete(`${BASE}/${id}`),
};