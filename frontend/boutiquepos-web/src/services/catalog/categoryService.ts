import apiClient from '../../api/apiClient';
import type { Category, CategoryFormData } from '../../types/catalog';

const BASE = '/categories';

export const categoryService = {
  getAll: (isActive = true): Promise<{ data: Category[] }> =>
    apiClient.get(BASE, { params: { isActive } }),

  getById: (id: string): Promise<{ data: Category }> =>
    apiClient.get(`${BASE}/${id}`),

  create: (data: CategoryFormData): Promise<{ data: Category }> =>
    apiClient.post(BASE, data),

  update: (id: string, data: CategoryFormData): Promise<{ data: Category }> =>
    apiClient.put(`${BASE}/${id}`, data),

  deactivate: (id: string): Promise<void> =>
    apiClient.delete(`${BASE}/${id}`),
};