// W1 slice 8b: time-limited support access (Owner only).
import apiClient from '../../api/apiClient';
import type { SupportAccessData, SupportGrant } from '../../types/supportAccess';

export const supportAccessService = {
  get: () => apiClient.get<SupportAccessData>('/organization/support-access'),

  setSupportAccount: (userId: string, isSupportAccount: boolean) =>
    apiClient.put(`/organization/support-access/accounts/${userId}`, { isSupportAccount }),

  open: (userId: string, hours: number, reason: string) =>
    apiClient.post<SupportGrant>('/organization/support-access/grants', { userId, hours, reason }),

  stop: (grantId: string) => apiClient.post(`/organization/support-access/grants/${grantId}/stop`),
};
