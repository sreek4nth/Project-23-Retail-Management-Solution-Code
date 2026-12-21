import apiClient from '../../api/apiClient';
import type { SellableProductSearchResult } from '../../types/billing';

export const productSearchService = {
  search: (searchTerm?: string, categoryId?: string): Promise<{ data: SellableProductSearchResult[] }> =>
    apiClient.get('/product-search', { params: { searchTerm, categoryId } }),
  // W2 slice 1 (GAP-W0-001): scanner lookup - only an exact barcode or SKU match, never a partial one.
  findByCode: (code: string): Promise<{ data: SellableProductSearchResult[] }> =>
    apiClient.get('/product-search', { params: { searchTerm: code, exact: true } }),
};