// W1 slice 6b: units of one item (variant). Every call returns the item's units again.
import apiClient from '../../api/apiClient';
import type { VariantUnit } from '../../types/units';

const base = (productId: string, variantId: string) => `/products/${productId}/variants/${variantId}/units`;

export const variantUnitService = {
  getAll: (productId: string, variantId: string) => apiClient.get<VariantUnit[]>(base(productId, variantId)),

  // The base unit can be set only once.
  setBase: (productId: string, variantId: string, unitId: string) =>
    apiClient.put<VariantUnit[]>(`${base(productId, variantId)}/base`, { unitId }),

  add: (productId: string, variantId: string, unitId: string, factor: number) =>
    apiClient.post<VariantUnit[]>(base(productId, variantId), { unitId, factor }),

  changeFactor: (productId: string, variantId: string, id: string, factor: number) =>
    apiClient.put<VariantUnit[]>(`${base(productId, variantId)}/${id}`, { factor }),

  remove: (productId: string, variantId: string, id: string) =>
    apiClient.delete<VariantUnit[]>(`${base(productId, variantId)}/${id}`),
};
