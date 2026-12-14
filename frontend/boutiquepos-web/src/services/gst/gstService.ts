// src/services/gst/gstService.ts
// Phase 7 — GST Configuration, HSN Management, GST Invoice, Printing API calls.
// All calls go through apiClient which auto-attaches Bearer token + X-Tenant-Slug.

import apiClient from '../../api/apiClient';
import type {
  GstConfiguration,
  SetupGstConfigRequest,
  HsnCode,
  HsnCodeFormData,
  ProductTaxMapping,
  SetProductTaxMappingRequest,
  GstInvoiceSummary,
  PrintInvoiceResponse,
  PrintHistoryEntry,
  AuditLogResponse,
  AuditLogQueryParams,
} from '../../types/gst';

// ─── 7.1 GST Configuration ────────────────────────────────────────────────────

export const gstConfigService = {
  get: async (): Promise<GstConfiguration | null> => {
    try {
      const { data } = await apiClient.get<GstConfiguration>('/gst-config');
      return data;
    } catch (err: unknown) {
      // 404 means not yet configured — return null, not an error
      if ((err as { response?: { status?: number } })?.response?.status === 404) return null;
      throw err;
    }
  },

  setup: async (request: SetupGstConfigRequest): Promise<GstConfiguration> => {
    const { data } = await apiClient.post<GstConfiguration>('/gst-config', request);
    return data;
  },

  update: async (request: SetupGstConfigRequest): Promise<GstConfiguration> => {
    const { data } = await apiClient.put<GstConfiguration>('/gst-config', request);
    return data;
  },
};

// ─── 7.2 HSN Management ───────────────────────────────────────────────────────

export const hsnService = {
  getAll: async (): Promise<HsnCode[]> => {
    const { data } = await apiClient.get<HsnCode[]>('/hsn');
    return data;
  },

  create: async (form: HsnCodeFormData): Promise<HsnCode> => {
    const { data } = await apiClient.post<HsnCode>('/hsn', form);
    return data;
  },

  update: async (id: string, form: HsnCodeFormData): Promise<HsnCode> => {
    const { data } = await apiClient.put<HsnCode>(`/hsn/${id}`, form);
    return data;
  },

  getVariantMapping: async (variantId: string): Promise<ProductTaxMapping | null> => {
    try {
      const { data } = await apiClient.get<ProductTaxMapping>(`/hsn/variant/${variantId}`);
      return data;
    } catch (err: unknown) {
      if ((err as { response?: { status?: number } })?.response?.status === 404) return null;
      throw err;
    }
  },

  mapToVariant: async (request: SetProductTaxMappingRequest): Promise<ProductTaxMapping> => {
    const { data } = await apiClient.post<ProductTaxMapping>('/hsn/map-variant', request);
    return data;
  },
};

// ─── 7.3 GST Invoice ─────────────────────────────────────────────────────────

export const gstInvoiceService = {
  getGstInvoice: async (saleId: string): Promise<GstInvoiceSummary> => {
    const { data } = await apiClient.get<GstInvoiceSummary>(`/gst-invoice/${saleId}`);
    return data;
  },
};

// ─── 7.4 Printing ─────────────────────────────────────────────────────────────

export const printService = {
  printInvoice: async (saleId: string): Promise<PrintInvoiceResponse> => {
    const { data } = await apiClient.post<PrintInvoiceResponse>(`/print/invoice/${saleId}`);
    return data;
  },

  reprintInvoice: async (saleId: string): Promise<PrintInvoiceResponse> => {
    const { data } = await apiClient.post<PrintInvoiceResponse>(`/print/reprint/${saleId}`);
    return data;
  },

  getHistory: async (saleId: string): Promise<PrintHistoryEntry[]> => {
    const { data } = await apiClient.get<PrintHistoryEntry[]>(`/print/history/${saleId}`);
    return data;
  },
};

// ─── 7.5 Audit Log ───────────────────────────────────────────────────────────

export const auditLogService = {
  getLogs: async (params: AuditLogQueryParams = {}): Promise<AuditLogResponse> => {
    const { data } = await apiClient.get<AuditLogResponse>('/audit-log', { params });
    return data;
  },
};