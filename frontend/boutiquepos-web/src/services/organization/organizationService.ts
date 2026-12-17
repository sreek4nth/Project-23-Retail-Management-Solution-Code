import apiClient from '../../api/apiClient';
import type { MyShopScope } from '../../types/organization';

export const organizationService = {
  // The server decides which shops this user may see.
  getMyScope: () => apiClient.get<MyShopScope>('/organization/my-scope'),
};