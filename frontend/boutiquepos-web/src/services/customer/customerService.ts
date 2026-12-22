import apiClient from '../../api/apiClient';
import type {
  Customer,
  CustomerFormData,
  CustomerPurchaseHistoryItem,
  CustomerSpendingSummary,
  RecordCollectionInput,
  OpenDue,
  RecordCollectionResult,
  CustomerCollectionHistoryItem,
  IssueCollectionReversalTokenResult,
  ReverseCollectionResult,
} from '../../types/customer';

const BASE = '/customers';

export const customerService = {
  getAll: (searchTerm?: string, isActive = true): Promise<{ data: Customer[] }> =>
    apiClient.get(BASE, { params: { searchTerm, isActive } }),

  getById: (id: string): Promise<{ data: Customer }> =>
    apiClient.get(`${BASE}/${id}`),

  create: (data: CustomerFormData): Promise<{ data: Customer }> =>
    apiClient.post(BASE, data),

  update: (id: string, data: CustomerFormData): Promise<{ data: Customer }> =>
    apiClient.put(`${BASE}/${id}`, data),

  getPurchaseHistory: (id: string): Promise<{ data: CustomerPurchaseHistoryItem[] }> =>
    apiClient.get(`${BASE}/${id}/purchase-history`),

  getSpendingSummary: (id: string): Promise<{ data: CustomerSpendingSummary }> =>
    apiClient.get(`${BASE}/${id}/spending-summary`),

  // ─── Collections (C4 Step 2) ───────────────────────────────────────────────
  // Posts against /api/collections, not /customers/*: the collection endpoints
  // live on their own controller per the backend route convention.

  recordCollection: (data: RecordCollectionInput): Promise<{ data: RecordCollectionResult }> =>
    apiClient.post('/collections', data),

  // W4 slice 2: open dues (oldest first) with their shop and legal entity.
  getOpenDues: (customerId: string): Promise<{ data: OpenDue[] }> =>
    apiClient.get(`/collections/${customerId}/open-dues`),

  getCollections: (customerId: string): Promise<{ data: CustomerCollectionHistoryItem[] }> =>
    apiClient.get(`/collections/${customerId}`),

  issueCollectionReversalToken: (
    collectionId: string,
    managerEmail: string,
    pin: string
  ): Promise<{ data: IssueCollectionReversalTokenResult }> =>
    apiClient.post(`/collections/${collectionId}/issue-reversal-token`, {
      managerEmail,
      pin,
    }),

  reverseCollection: (
    collectionId: string,
    approvalTokenId: string
  ): Promise<{ data: ReverseCollectionResult }> =>
    apiClient.post(`/collections/${collectionId}/reverse`, { approvalTokenId }),
};
