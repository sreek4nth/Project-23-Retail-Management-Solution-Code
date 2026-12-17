import apiClient from '../../api/apiClient';
import type {
  GrantRequest,
  LegalEntityNode,
  MyShopScope,
  OrganizationFormData,
  OrganizationKind,
  ShopGrant,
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