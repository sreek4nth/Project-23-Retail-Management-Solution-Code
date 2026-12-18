// W1 slice 7a: five selling rates of one item and their change history.
import apiClient from '../../api/apiClient';
import { settingsService } from '../settings/settingsService';
import type { PriceHistory, VariantRate, VariantRateChange } from '../../types/rates';

const base = (productId: string, variantId: string) => `/products/${productId}/variants/${variantId}/rates`;

export const variantRateService = {
  getAll: (productId: string, variantId: string) => apiClient.get<VariantRate[]>(base(productId, variantId)),

  // Saves all five slots; a slot with price null has no rate.
  save: (productId: string, variantId: string, rates: VariantRate[]) =>
    apiClient.put<VariantRate[]>(base(productId, variantId), { rates }),

  getHistory: (productId: string, variantId: string) =>
    apiClient.get<VariantRateChange[]>(`${base(productId, variantId)}/history`),

  // W1 slice 7b: prices the item was sold and bought at; optional customer or supplier filter.
  getPriceHistory: (productId: string, variantId: string, filter: { customerId?: string; supplierId?: string } = {}) =>
    apiClient.get<PriceHistory>(`${base(productId, variantId)}/price-history`, { params: filter }),

  // The five slot names from company settings ("Rate 1".."Rate 5" until DEC-03 gives real names).
  getNames: async (): Promise<string[]> => {
    const { data } = await settingsService.getEffective({ id: 'company', label: 'Company', level: 'Group', scopeId: '' });
    return [1, 2, 3, 4, 5].map((slot) => data.find((s) => s.key === `catalog.rate_name_${slot}`)?.value?.trim() || `Rate ${slot}`);
  },
};
