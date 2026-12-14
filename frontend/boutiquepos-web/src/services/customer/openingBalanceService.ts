// src/services/customer/openingBalanceService.ts
// C4 final run — G-01 customer opening due. Owner/Manager only at the API.
import apiClient from '../../api/apiClient';

export interface OpeningDueEntry {
  ledgerId: string;
  amount: number;
  asOfDate: string;          // yyyy-MM-dd
  notes?: string;
  recordedAt: string;
  recordedBy: string;
  isReversed: boolean;
  reversedAt?: string;
  reversedBy?: string;
  reversalReason?: string;
  appliedByCollections: number;
}

export const openingBalanceService = {
  list: async (customerId: string): Promise<OpeningDueEntry[]> =>
    (await apiClient.get(`/customers/${customerId}/opening-balance`)).data,

  post: async (customerId: string, body: { amount: number; asOfDate: string; reference?: string; reason: string }): Promise<OpeningDueEntry> =>
    (await apiClient.post(`/customers/${customerId}/opening-balance`, body)).data,

  reverse: async (customerId: string, ledgerId: string, body: { managerEmail: string; pin: string; reason: string }): Promise<OpeningDueEntry> =>
    (await apiClient.post(`/customers/${customerId}/opening-balance/${ledgerId}/reverse`, body)).data,
};
