// C4 P0-5 (DEC-06 #7): void a whole posted sale.
//   POST /api/sales/{id}/void-token  - manager email + PIN -> 60 s token bound to sale, total, reason
//   POST /api/sales/{id}/void        - performs the void (allowed only while the sale's shift is open)
import apiClient from '../../api/apiClient';

export interface SaleVoidTokenResponse {
  approvalTokenId: string;
  managerName: string;
  expiresAt: string;
  grandTotal: number;
}

export interface SaleVoidResponse {
  saleVoidId: string;
  saleId: string;
  voidedAt: string;
  grandTotal: number;
  cashReturned: number;
  nonCashReturned: number;
  creditReversed: number;
  storeCreditReissued: number;
}

export const saleVoidService = {
  requestToken: async (saleId: string, reason: string, managerEmail: string, pin: string) => {
    const { data } = await apiClient.post<SaleVoidTokenResponse>(`/sales/${saleId}/void-token`, {
      reason, managerEmail, pin,
    });
    return data;
  },
  voidSale: async (saleId: string, reason: string, approvalTokenId: string) => {
    const { data } = await apiClient.post<SaleVoidResponse>(`/sales/${saleId}/void`, { reason, approvalTokenId });
    return data;
  },
};
