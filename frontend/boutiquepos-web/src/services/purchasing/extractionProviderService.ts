// W3 slice 9: optional outside reading provider. Settings, test and on/off are owner-only on the server.
import apiClient from '../../api/apiClient';
import type { ProviderOverview, ProviderSettings } from '../../types/extractionProvider';
import type { SupplierDocument } from '../../types/supplierDocument';

export type ProviderSettingsInput = Omit<ProviderSettings, 'isEnabled' | 'version' | 'connectionTestPassed' | 'lastProbeOkAt'> & { expectedVersion: number };

export const extractionProviderService = {
  overview: async (): Promise<ProviderOverview> => (await apiClient.get<ProviderOverview>('/extraction-provider')).data,
  save: async (input: ProviderSettingsInput): Promise<ProviderSettings> => (await apiClient.put<ProviderSettings>('/extraction-provider', input)).data,
  probe: async (): Promise<ProviderSettings> => (await apiClient.post<ProviderSettings>('/extraction-provider/probe', {})).data,
  setEnabled: async (enabled: boolean): Promise<ProviderSettings> => (await apiClient.post<ProviderSettings>('/extraction-provider/enabled', { enabled })).data,
  readDocument: async (documentId: string): Promise<SupplierDocument> =>
    (await apiClient.post<SupplierDocument>(`/supplier-documents/${documentId}/provider-read`, {})).data,
};
