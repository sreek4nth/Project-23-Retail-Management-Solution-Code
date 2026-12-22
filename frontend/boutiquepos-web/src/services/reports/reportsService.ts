// src/services/reports/reportsService.ts
// Phase 6 — All reporting API calls. Uses the shared apiClient (tenant header auto-attached).

import apiClient from '../../api/apiClient';
import type {
  DashboardSummary,
  SalesReport,
  StockMovementSummaryResponse,
  ProductAnalyticsResponse,
  CustomerAnalyticsResponse,
  MarginReport,
  TaxHsnReport,
  CustomerBalancesReport,
  SupplierPayablesReport,
  InventoryValuationReport,
} from '../../types/reports';

// ── 6.1 Dashboard ─────────────────────────────────────────────────────────────

export const dashboardService = {
  getSummary: async (): Promise<DashboardSummary> => {
    const { data } = await apiClient.get<DashboardSummary>('/dashboard/summary');
    return data;
  },
};

// ── 6.2 Sales Report ──────────────────────────────────────────────────────────

export interface SalesReportParams {
  fromDate: string;   // yyyy-MM-dd
  toDate:   string;
  groupBy?: 'Daily' | 'Weekly' | 'Monthly';
}

export const salesReportService = {
  getReport: async (params: SalesReportParams): Promise<SalesReport> => {
    const { data } = await apiClient.get<SalesReport>('/reports/sales', { params });
    return data;
  },
};

// ── 6.3 Inventory — Stock Movement ───────────────────────────────────────────

export interface StockMovementParams {
  fromDate?: string;
  toDate?:   string;
}

export const inventoryReportService = {
  getStockMovement: async (params?: StockMovementParams): Promise<StockMovementSummaryResponse> => {
    const { data } = await apiClient.get<StockMovementSummaryResponse>(
      '/reports/stock-movement',
      { params }
    );
    return data;
  },
};

// ── 6.4 Product Analytics ─────────────────────────────────────────────────────

export interface ProductAnalyticsParams {
  fromDate: string;
  toDate:   string;
  topN?:    number;
}

export const productAnalyticsService = {
  getAnalytics: async (params: ProductAnalyticsParams): Promise<ProductAnalyticsResponse> => {
    const { data } = await apiClient.get<ProductAnalyticsResponse>(
      '/reports/products',
      { params }
    );
    return data;
  },
};

// ── 6.5 Customer Analytics ───────────────────────────────────────────────────

export interface CustomerAnalyticsParams {
  fromDate: string;
  toDate:   string;
  topN?:    number;
}

export const customerAnalyticsService = {
  getAnalytics: async (params: CustomerAnalyticsParams): Promise<CustomerAnalyticsResponse> => {
    const { data } = await apiClient.get<CustomerAnalyticsResponse>(
      '/reports/customers',
      { params }
    );
    return data;
  },
};


// ── C4 follow-up: Margin, Tax/HSN, Customer Balances, Supplier Payables ──────
// Existed on the backend (Section C of the C4 review) with no frontend
// service at all - these 4 report endpoints were never callable from the app.

export interface DateRangeParams {
  fromDate: string;
  toDate:   string;
}

export const marginReportService = {
  getReport: async (params: DateRangeParams): Promise<MarginReport> => {
    const { data } = await apiClient.get<MarginReport>('/reports/margin', { params });
    return data;
  },
};

export const taxHsnReportService = {
  getReport: async (params: DateRangeParams): Promise<TaxHsnReport> => {
    const { data } = await apiClient.get<TaxHsnReport>('/reports/tax-hsn', { params });
    return data;
  },
};

export const customerBalancesReportService = {
  // Owner-only, point-in-time snapshot - no date range.
  getReport: async (legalEntityId?: string | null): Promise<CustomerBalancesReport> => {
    const { data } = await apiClient.get<CustomerBalancesReport>('/reports/customer-balances',
      legalEntityId ? { params: { legalEntityId } } : undefined);
    return data;
  },
};

export const supplierPayablesReportService = {
  // Owner-only, point-in-time snapshot - no date range.
  getReport: async (legalEntityId?: string | null): Promise<SupplierPayablesReport> => {
    const { data } = await apiClient.get<SupplierPayablesReport>('/reports/supplier-payables',
      legalEntityId ? { params: { legalEntityId } } : undefined);
    return data;
  },
};

// C4 final run (B.12): owner-only, weighted-average valuation (ADR-006 D3.4).
export const inventoryValuationReportService = {
  getReport: async (): Promise<InventoryValuationReport> => {
    const { data } = await apiClient.get<InventoryValuationReport>('/reports/inventory-valuation');
    return data;
  },
};
