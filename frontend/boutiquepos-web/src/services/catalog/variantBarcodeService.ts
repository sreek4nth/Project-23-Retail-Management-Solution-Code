// W7-4 (GAP-W7-003): barcodes of one item (variant). Every change returns the item's barcodes again.
import apiClient from '../../api/apiClient';
import type { VariantBarcode, VariantBarcodeInput } from '../../types/units';

const base = (productId: string, variantId: string) => `/products/${productId}/variants/${variantId}/barcodes`;

export const variantBarcodeService = {
  getAll: (productId: string, variantId: string) => apiClient.get<VariantBarcode[]>(base(productId, variantId)),

  add: (productId: string, variantId: string, input: VariantBarcodeInput) =>
    apiClient.post<VariantBarcode[]>(base(productId, variantId), input),

  correct: (productId: string, variantId: string, id: string, input: VariantBarcodeInput) =>
    apiClient.put<VariantBarcode[]>(`${base(productId, variantId)}/${id}`, input),

  remove: (productId: string, variantId: string, id: string) =>
    apiClient.delete<VariantBarcode[]>(`${base(productId, variantId)}/${id}`),
};
