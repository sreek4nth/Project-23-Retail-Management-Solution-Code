// W3 slice 5: supplier documents. Taking in, saving and approving change no stock or money.
// Posting is fixed per document on the server, so a retry (or a second click) cannot post twice.
import apiClient from '../../api/apiClient';
import type { SupplierDocument, SupplierDocumentDraft, SupplierDocumentList, SupplierDocumentReview, SupplierDocumentStatus } from '../../types/supplierDocument';

export const supplierDocumentService = {
  list: async (status?: SupplierDocumentStatus, page = 1): Promise<SupplierDocumentList> =>
    (await apiClient.get<SupplierDocumentList>('/supplier-documents', { params: { status: status || undefined, page, pageSize: 25 } })).data,

  takeIn: async (file: File): Promise<SupplierDocument> => {
    const form = new FormData();
    form.append('file', file);
    return (await apiClient.post<SupplierDocument>('/supplier-documents', form, { headers: { 'Content-Type': 'multipart/form-data' } })).data;
  },

  get: async (id: string): Promise<SupplierDocument> => (await apiClient.get<SupplierDocument>(`/supplier-documents/${id}`)).data,

  // W3 slice 8: review workspace figures for the saved draft (changes nothing).
  review: async (id: string): Promise<SupplierDocumentReview> => (await apiClient.get<SupplierDocumentReview>(`/supplier-documents/${id}/review`)).data,

  file: async (id: string): Promise<Blob> => (await apiClient.get<Blob>(`/supplier-documents/${id}/file`, { responseType: 'blob' })).data,

  saveDraft: async (id: string, expectedVersion: number, draft: SupplierDocumentDraft): Promise<SupplierDocument> =>
    (await apiClient.put<SupplierDocument>(`/supplier-documents/${id}/draft`, { expectedVersion, draft })).data,

  approve: async (id: string, version: number): Promise<SupplierDocument> =>
    (await apiClient.post<SupplierDocument>(`/supplier-documents/${id}/approve`, { version })).data,

  reject: async (id: string, reason: string): Promise<SupplierDocument> =>
    (await apiClient.post<SupplierDocument>(`/supplier-documents/${id}/reject`, { reason })).data,

  // The key only names the action in the operations journal; the server's posting key is per document.
  post: async (id: string): Promise<SupplierDocument> =>
    (await apiClient.post<SupplierDocument>(`/supplier-documents/${id}/post`, {}, { headers: { 'Idempotency-Key': `doc-post-${id}` } })).data,
};

export const STATUS_LABEL: Record<SupplierDocumentStatus, string> = {
  Received: 'Received',
  ReviewRequired: 'Needs review',
  Approved: 'Approved',
  Posted: 'Posted',
  Rejected: 'Rejected',
};
