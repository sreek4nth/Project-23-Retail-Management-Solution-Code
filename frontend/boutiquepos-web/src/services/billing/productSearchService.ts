import apiClient from '../../api/apiClient';
import type { SellableProductSearchResult } from '../../types/billing';

export const productSearchService = {
  search: (searchTerm?: string, categoryId?: string): Promise<{ data: SellableProductSearchResult[] }> =>
    apiClient.get('/product-search', { params: { searchTerm, categoryId } }),
};