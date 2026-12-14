import apiClient from '../../api/apiClient';
import type { ProductVariant, VariantFormData } from '../../types/catalog';

const base = (productId: string) => `/products/${productId}/variants`;

export const variantService = {
  getAll: (productId: string, isActive = true): Promise<{ data: ProductVariant[] }> =>
    apiClient.get(base(productId), { params: { isActive } }),

  getById: (productId: string, variantId: string): Promise<{ data: ProductVariant }> =>
    apiClient.get(`${base(productId)}/${variantId}`),

  create: (productId: string, data: VariantFormData): Promise<{ data: ProductVariant }> =>
    apiClient.post(base(productId), data),

  update: (productId: string, variantId: string, data: VariantFormData): Promise<{ data: ProductVariant }> =>
    apiClient.put(`${base(productId)}/${variantId}`, data),

  deactivate: (productId: string, variantId: string): Promise<void> =>
    apiClient.delete(`${base(productId)}/${variantId}`),
};