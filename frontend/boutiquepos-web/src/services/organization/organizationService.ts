import apiClient from '../../api/apiClient';
import type {
  GrantRequest,
  LegalEntityNode,
  MyShopScope,
  OrganizationFormData,
  OrganizationKind,
  ShopGrant,
  StaffAccount,
  StaffMember,
} from '../../types/organization';

export const organizationService = {
  // The server decides which shops this user may see.
  getMyScope: () => apiClient.get<MyShopScope>('/organization/my-scope'),

  getStructure: () => apiClient.get<LegalEntityNode[]>('/organization/structure'),

    // Staff access (owner only).
  getStaff: () => apiClient.get<StaffMember[]>('/organization/staff'),
  getGrants: () => apiClient.get<ShopGrant[]>('/organization/grants'),
  grantAccess: (request: GrantRequest) => apiClient.post('/organization/grants', request),
  revokeAccess: (grantId: string) => apiClient.post(`/organization/grants/${grantId}/revoke`),

  // W6-C06: staff logins, switch off / on and role (owner only; the server checks). Earlier sign-ins stop working.
  getStaffAccounts: () => apiClient.get<StaffAccount[]>('/organization/staff/accounts'),
  setStaffActive: (userId: string, isActive: boolean, reason: string) =>
    apiClient.post<StaffAccount>(`/organization/staff/${userId}/active`, { isActive, reason: reason.trim() }),
  setStaffRole: (userId: string, role: StaffAccount['role'], reason: string) =>
    apiClient.post<StaffAccount>(`/organization/staff/${userId}/role`, { role, reason: reason.trim() }),

  // W6 F-84: owner sets or corrects a legal entity's name and GSTIN. Saved bills keep theirs.
  updateEntity: (legalEntityId: string, name: string, gstin: string) =>
    apiClient.put(`/organization/legal-entities/${legalEntityId}`, { name: name.trim(), gstin: gstin.trim() || null }),

  // parentId: the legal entity for a shop; the shop for a godown or counter.
  create: (kind: OrganizationKind, parentId: string, form: OrganizationFormData) => {
    const { name, code, gstin } = form;
    switch (kind) {
      case 'entity':
        return apiClient.post('/organization/legal-entities', { name, gstin: gstin.trim() || null });
      case 'shop':
        return apiClient.post('/organization/shops', { legalEntityId: parentId, code, name });
      case 'godown':
        return apiClient.post(`/organization/shops/${parentId}/godowns`, { code, name });
      case 'counter':
        return apiClient.post(`/organization/shops/${parentId}/counters`, { code, name });
    }
  },
};