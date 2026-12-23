// W5 slice 2 (W5-02; NR-20): business reports (read only). The server decides which shops a user may see.
import apiClient from '../../api/apiClient';
import type {
  BusinessSummary, DocumentFilter, ItemDimension, ItemReport, ItemSort, PurchaseReport, ReportDocuments,
  ReportScopeParams, StockDimension, StockReport,
} from '../../types/businessReports';

/** Only the fields the chosen scope needs are sent. */
export function scopeParams(p: ReportScopeParams): Record<string, string> {
  const out: Record<string, string> = { scope: p.scope, from: p.from, to: p.to };
  if (p.scope === 'Shop' && p.shopId) out.shopId = p.shopId;
  if (p.scope === 'Entity' && p.legalEntityId) out.legalEntityId = p.legalEntityId;
  return out;
}

export const NO_BRAND = '00000000-0000-0000-0000-000000000000';

export const businessReportsService = {
  summary: async (p: ReportScopeParams, period: 'day' | 'month'): Promise<BusinessSummary> =>
    (await apiClient.get<BusinessSummary>('/business-reports/summary', { params: { ...scopeParams(p), period } })).data,
  items: async (p: ReportScopeParams, dimension: ItemDimension, sortBy: ItemSort, top: number): Promise<ItemReport> =>
    (await apiClient.get<ItemReport>('/business-reports/items', { params: { ...scopeParams(p), dimension, sortBy, top } })).data,
  purchases: async (p: ReportScopeParams, top: number): Promise<PurchaseReport> =>
    (await apiClient.get<PurchaseReport>('/business-reports/purchases', { params: { ...scopeParams(p), top } })).data,
  // Stock is "now": the dates are not sent.
  stock: async (p: ReportScopeParams, dimension: StockDimension): Promise<StockReport> => {
    const params: Record<string, string | number> = { ...scopeParams(p), dimension, top: 100 };
    delete params.from;
    delete params.to;
    return (await apiClient.get<StockReport>('/business-reports/stock', { params })).data;
  },
  documents: async (p: ReportScopeParams, f: DocumentFilter, page: number): Promise<ReportDocuments> => {
    const params: Record<string, string | number> = { ...scopeParams(p), kind: f.kind, page };
    if (f.from) params.from = f.from;
    if (f.to) params.to = f.to;
    if (f.brandId) params.brandId = f.brandId;
    if (f.categoryId) params.categoryId = f.categoryId;
    if (f.productId) params.productId = f.productId;
    if (f.supplierId) params.supplierId = f.supplierId;
    return (await apiClient.get<ReportDocuments>('/business-reports/documents', { params })).data;
  },
};

export const money = (n: number | null | undefined) =>
  n === null || n === undefined ? '—' : '₹' + n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export const qty = (n: number) => n.toLocaleString('en-IN', { maximumFractionDigits: 3 });

/** Where a drill-down row opens. */
export const documentLink = (kind: 'sale' | 'return' | 'purchase', id: string) =>
  kind === 'sale' ? `/invoices/${id}` : kind === 'return' ? `/returns/${id}` : `/supplier-bills/${id}/costing`;
