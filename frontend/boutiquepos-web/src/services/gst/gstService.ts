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
  PrintProfile,
  ReceiptFormat,
  ShareInvoiceResponse,
  TestPrintResponse,
  AuditLogResponse,
  AuditLogQueryParams,
} from '../../types/gst';
import { pendingSlot, sendWithOperationKey } from '../operations/operationKey';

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
  // W5 slice 3: records one numbered copy (Original, then Reprint 2, 3, ...) with an operation ID, so a lost answer
  // is sent again with the same ID and recorded once. A lost answer becomes UncertainResult (never a success).
  printInvoice: (saleId: string, receiptFormat: ReceiptFormat = 'Thermal', reason?: string): Promise<PrintInvoiceResponse> => {
    const body = { receiptFormat, reason: reason?.trim() || undefined };
    return sendWithOperationKey(pendingSlot(`invoicePrint:${saleId}`, body), async (key) =>
      (await apiClient.post<PrintInvoiceResponse>(`/print/invoice/${saleId}`, body, { headers: { 'Idempotency-Key': key } })).data);
  },

  reprintInvoice: (saleId: string, reason?: string): Promise<PrintInvoiceResponse> =>
    printService.printInvoice(saleId, 'Thermal', reason),

  profile: async (shopId?: string | null): Promise<PrintProfile> =>
    (await apiClient.get<PrintProfile>('/print/profile', { params: shopId ? { shopId } : {} })).data,

  testPrint: async (format: ReceiptFormat, shopId?: string | null): Promise<TestPrintResponse> =>
    (await apiClient.post<TestPrintResponse>('/print/test', { format, shopId: shopId ?? null })).data,

  // The server builds the text and records that a share was opened; the user sends it from WhatsApp themselves.
  share: async (saleId: string, channel: 'whatsapp' | 'copy'): Promise<ShareInvoiceResponse> =>
    (await apiClient.post<ShareInvoiceResponse>(`/print/share/${saleId}`, { channel })).data,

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